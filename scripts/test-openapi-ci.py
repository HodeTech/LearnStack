#!/usr/bin/env python3
"""Falsifiable controls for event selection, snapshot admission and bootstrap."""
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import textwrap
import unittest
from urllib.error import HTTPError
from unittest.mock import patch

MODULE_SPEC = importlib.util.spec_from_file_location('openapi_ci', Path(__file__).with_name('openapi-ci.py'))
ci = importlib.util.module_from_spec(MODULE_SPEC)
MODULE_SPEC.loader.exec_module(ci)
TOOL_SPEC = importlib.util.spec_from_file_location('install_oasdiff', Path(__file__).with_name('install-oasdiff.py'))
installer = importlib.util.module_from_spec(TOOL_SPEC)
TOOL_SPEC.loader.exec_module(installer)
REAL_RUN = subprocess.run
ADR_PATH = 'docs/decisions/0096-p035-administration-contract-baseline.md'
CARRIER_PATH = 'backend/openapi/policy/transition-0096.json'
EMPTY = {'openapi': '3.1.0', 'info': {'title': 'Fixture', 'version': '1'}, 'paths': {}}
CURRENT = {**EMPTY, 'paths': {'/api/v1/fixture': {'get': {'responses': {'200': {'description': 'OK'}}}}}}


class DownloadControls(unittest.TestCase):
    @staticmethod
    def error(code, headers=None):
        return HTTPError(installer.URL, code, 'test response', headers or {}, io.BytesIO())

    def test_gateway_recovery_uses_the_same_release_and_does_not_reset_the_clock(self):
        busy = self.error(503, {'Retry-After': '5'})
        gateway = self.error(502)
        with (patch.object(installer.urllib.request, 'urlopen', side_effect=[busy, gateway, io.BytesIO(b'archive')]) as fetch,
              patch.object(installer.time, 'monotonic', side_effect=[10, 10, 11, 16, 17, 21]),
              patch.object(installer.time, 'sleep') as sleep):
            self.assertEqual(b'archive', installer.download())
        self.assertEqual([(installer.URL,)] * 3, [c.args for c in fetch.call_args_list])
        self.assertEqual([60, 54, 49], [c.kwargs['timeout'] for c in fetch.call_args_list])
        self.assertEqual([(5,), (4,)], [c.args for c in sleep.call_args_list])
        self.assertTrue(busy.closed and gateway.closed)

    def test_permanent_failures_and_long_backoff_do_not_retry(self):
        for error in (self.error(404), self.error(403), self.error(503, {'Retry-After': '90'}),
                      self.error(503, {'Retry-After': 'invalid'})):
            with (self.subTest(error=error), patch.object(installer.urllib.request, 'urlopen', side_effect=error) as fetch,
                  patch.object(installer.time, 'sleep') as sleep):
                with self.assertRaises(HTTPError):
                    installer.download()
                fetch.assert_called_once()
                sleep.assert_not_called()

    def test_repeated_unavailability_fails_after_three_attempts(self):
        with (patch.object(installer.urllib.request, 'urlopen', side_effect=[self.error(504) for _ in range(3)]) as fetch,
              patch.object(installer.time, 'sleep') as sleep):
            with self.assertRaises(HTTPError):
                installer.download()
        self.assertEqual(3, fetch.call_count)
        self.assertEqual(2, sleep.call_count)

    def test_a_delayed_wakeup_cannot_start_another_download_after_expiry(self):
        with (patch.object(installer.urllib.request, 'urlopen', side_effect=self.error(503)) as fetch,
              patch.object(installer.time, 'monotonic', side_effect=[10, 10, 11, 70]),
              patch.object(installer.time, 'sleep')):
            with self.assertRaises(TimeoutError):
                installer.download()
            fetch.assert_called_once()

    def test_retry_cannot_admit_an_archive_with_the_wrong_digest(self):
        with (tempfile.TemporaryDirectory() as temp, patch.object(installer.sys, 'platform', 'linux'),
              patch.object(installer.platform, 'machine', return_value='x86_64'),
              patch.object(installer.sys, 'argv', ['install-oasdiff.py', temp]),
              patch.object(installer.urllib.request, 'urlopen', side_effect=[self.error(503), io.BytesIO(b'bad')]) as fetch,
              patch.object(installer.time, 'sleep')):
            with self.assertRaisesRegex(ValueError, 'checksum mismatch'):
                installer.main()
            self.assertEqual(2, fetch.call_count)
            self.assertEqual([], list(Path(temp).iterdir()))


class SnapshotControls(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix='learnstack-openapi-control-')
        self.root = Path(self.temporary.name)
        self.root_patch = patch.object(ci, 'ROOT', self.root)
        self.root_patch.start()
        self.git('init', '-q')
        # Finish fixture-owned maintenance before TemporaryDirectory removes it.
        self.git('config', 'maintenance.autoDetach', 'false')
        self.git('config', 'user.name', 'Compatibility test')
        self.git('config', 'user.email', 'test@example.invalid')
        (self.root / 'fixture.txt').write_text('Synthetic git data, not a project checkout.\n')
        self.base = self.save()

    def tearDown(self):
        self.root_patch.stop()
        self.temporary.cleanup()

    def git(self, *arguments):
        return REAL_RUN(['git', *arguments], cwd=self.root, check=True, capture_output=True).stdout.decode().strip()

    def save(self, value=None):
        file = self.root / ci.SNAPSHOT
        if value is not None:
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text(json.dumps(value))
        self.git('add', '.')
        self.git('-c', 'core.hooksPath=/dev/null', 'commit', '-qm', 'Synthetic control')
        return self.git('rev-parse', 'HEAD')

    def run_ci(self, base, head):
        def run(command, **kwargs):
            if command[0] == sys.executable:
                return subprocess.CompletedProcess(command, 0)
            return REAL_RUN(command, **kwargs)
        with patch.object(sys, 'argv', ['openapi-ci.py', '--base', base, '--head', head,
                '--tool', str(self.root / 'tool'), '--output', str(self.root / 'reports')]), \
                patch.object(ci.subprocess, 'run', side_effect=run), \
                patch.object(ci.transition, 'execution_identity', return_value={}):
            # This fixture isolates verified Git selection from the comparator;
            # TransitionControls supplies actual input files and tool identities.
            return ci.main()

    def select_event(self, event, head, before='', pr_base='', pr_head='', manual_base=''):
        workflow = (Path(__file__).resolve().parents[1] / '.github/workflows/ci.yml').read_text()
        selections = re.findall(r'(?m)^          case "\$EVENT_NAME" in\n(?:.*\n)*?          esac\n', workflow)
        self.assertEqual(1, len(selections), 'Exercise the actual workflow event selector')
        script = 'set -euo pipefail\n' + textwrap.dedent(selections[0])
        script += '\nprintf "%s\\n%s\\n" "$openapi_base" "$openapi_head"\n'
        result = REAL_RUN(['bash', '-c', script], cwd=self.root, check=True, capture_output=True, text=True,
            env={**os.environ, 'EVENT_NAME': event, 'HEAD_SHA': head, 'PUSH_BEFORE_SHA': before,
                 'PR_BASE_SHA': pr_base, 'PR_HEAD_SHA': pr_head, 'MANUAL_BASE_REF': manual_base})
        return result.stdout.splitlines()

    def test_new_branch_push_uses_the_selected_heads_verified_parent(self):
        parent = self.save(CURRENT)
        head = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Selected head'}})
        self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Later checkout'}})
        base_ref, head_ref = self.select_event('push', head, before='0' * 40)
        self.assertEqual(parent, ci.commit(base_ref))
        self.assertEqual(head, head_ref)
        self.assertEqual(0, self.run_ci(base_ref, head_ref))
        recorded = json.loads((self.root / 'reports/commits.json').read_text())
        self.assertEqual((parent, head, False), (recorded['base'], recorded['head'], recorded['firstBaseline']))

    def test_existing_branch_push_preserves_before_across_multiple_commits(self):
        before = self.save(CURRENT)
        self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Intermediate'}})
        head = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Head'}})
        self.assertEqual([before, head], self.select_event('push', head, before=before))

    def test_pull_request_preserves_its_base_and_head(self):
        head = self.save(CURRENT)
        self.assertEqual([self.base, head], self.select_event('pull_request', 'unused-runner-head',
            before='0' * 40, pr_base=self.base, pr_head=head))

    def test_manual_run_preserves_its_explicit_base_ref(self):
        self.git('branch', 'manual-base', self.base)
        head = self.save(CURRENT)
        base_ref, head_ref = self.select_event('workflow_dispatch', head, manual_base='manual-base')
        self.assertEqual('manual-base', base_ref)
        self.assertEqual(self.base, ci.commit(base_ref))
        self.assertEqual(head, head_ref)

    def test_unknown_event_is_refused(self):
        with self.assertRaises(subprocess.CalledProcessError) as error:
            self.select_event('pull_request_target', self.base)
        self.assertIn('Unsupported OpenAPI event', error.exception.stderr)

    def test_new_branch_push_without_a_parent_is_refused(self):
        base_ref, head_ref = self.select_event('push', self.base, before='0' * 40)
        with patch.object(ci, 'bootstrap') as bootstrap, self.assertRaises(subprocess.CalledProcessError):
            self.run_ci(base_ref, head_ref)
        bootstrap.assert_not_called()

    def test_missing_head_snapshot_is_refused_before_bootstrap(self):
        with patch.object(ci, 'bootstrap') as bootstrap, self.assertRaisesRegex(ValueError, 'Head snapshot'):
            self.run_ci(self.base, self.base)
        bootstrap.assert_not_called()

    def test_deleted_head_snapshot_is_not_a_new_bootstrap(self):
        previous = self.save(CURRENT)
        (self.root / ci.SNAPSHOT).unlink()
        deleted = self.save()
        with patch.object(ci, 'bootstrap') as bootstrap, self.assertRaisesRegex(ValueError, 'Head snapshot'):
            self.run_ci(previous, deleted)
        bootstrap.assert_not_called()

    def test_fixture_maintenance_finishes_before_the_commit_returns(self):
        with tempfile.TemporaryDirectory(prefix='learnstack-openapi-maintenance-') as temporary:
            evidence = Path(temporary)
            configuration = evidence / 'gitconfig'
            configuration.write_text(
                '[maintenance]\n autoDetach = true\n strategy = gc\n'
                '[maintenance "commit-graph"]\n enabled = true\n auto = -1\n'
                '[maintenance "gc"]\n enabled = false\n'
                '[gc]\n autoDetach = true\n'
                '[commit]\n gpgSign = false\n')
            trace = evidence / 'trace.jsonl'
            environment = {key: value for key, value in os.environ.items() if not key.startswith('GIT_')}
            environment.update(GIT_CONFIG_GLOBAL=str(configuration), GIT_CONFIG_NOSYSTEM='1',
                GIT_TRACE2_EVENT=str(trace))
            with patch.dict(os.environ, environment, clear=True):
                self.git('-c', 'core.hooksPath=/dev/null', 'commit', '--allow-empty', '-qm', 'Maintenance control')
            events = [json.loads(line) for line in trace.read_text().splitlines()]
            starts = [event for event in events if event.get('event') == 'start']
            parent = starts[0]['sid']
            maintenance = next(event for event in starts if 'maintenance' in event['argv'])
            graphs = {event['sid'] for event in starts if 'commit-graph' in event['argv']}
            self.assertEqual(1, len(graphs), 'Force real maintenance, not an idle no-op')
            parent_exit = next(index for index, event in enumerate(events)
                if event.get('event') == 'exit' and event['sid'] == parent)
            graph_exit = next(index for index, event in enumerate(events)
                if event.get('event') == 'exit' and event['sid'] in graphs)
            self.assertLess(graph_exit, parent_exit, 'Actual maintenance must finish before commit returns')
            self.assertEqual(0, events[graph_exit]['code'], 'The forced graph write must succeed')
            self.assertIn('--no-detach', maintenance['argv'])
            self.assertTrue((self.root / '.git/objects/info/commit-graphs/commit-graph-chain').is_file())

    def test_missing_verified_ref_is_not_bootstrap(self):
        head = self.save(CURRENT)
        with patch.object(ci, 'bootstrap') as bootstrap, self.assertRaises(subprocess.CalledProcessError):
            self.run_ci('missing-control-ref', head)
        bootstrap.assert_not_called()

    def test_missing_snapshot_requires_actual_bootstrap_proof(self):
        head = self.save(CURRENT)
        with patch.object(ci, 'bootstrap', side_effect=ValueError('Existing v1 operations')) as bootstrap, self.assertRaisesRegex(ValueError, 'Existing v1'):
            self.run_ci(self.base, head)
        bootstrap.assert_called_once_with(self.base, self.root / 'reports')

    def test_bootstrap_fetch_or_build_error_does_not_pass(self):
        head = self.save(CURRENT)
        with patch.object(ci, 'bootstrap', side_effect=subprocess.CalledProcessError(1, 'dotnet')), self.assertRaises(subprocess.CalledProcessError):
            self.run_ci(self.base, head)

    def test_verified_operation_free_base_is_the_only_bootstrap_success(self):
        head = self.save(CURRENT)
        with patch.object(ci, 'bootstrap', return_value=json.dumps(EMPTY).encode()) as bootstrap:
            self.assertEqual(0, self.run_ci(self.base, head))
        bootstrap.assert_called_once()
        self.assertTrue(json.loads((self.root / 'reports/commits.json').read_text())['firstBaseline'])

    def test_existing_snapshot_never_uses_the_bootstrap_exception(self):
        previous = self.save(CURRENT)
        head = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Updated'}})
        with patch.object(ci, 'bootstrap') as bootstrap:
            self.assertEqual(0, self.run_ci(previous, head))
        bootstrap.assert_not_called()
        self.assertFalse(json.loads((self.root / 'reports/commits.json').read_text())['firstBaseline'])

    def test_empty_head_is_refused(self):
        head = self.save(EMPTY)
        with self.assertRaisesRegex(ValueError, 'no v1 operations'):
            self.run_ci(self.base, head)




class TransitionControls(unittest.TestCase):
    """Synthetic Git/tool identities exercise admission, not actual tool qualification."""
    git = SnapshotControls.git
    save = SnapshotControls.save
    tearDown = SnapshotControls.tearDown

    def setUp(self):
        SnapshotControls.setUp(self)
        import copy
        self.copy = copy.deepcopy
        self.t = ci.transition
        self.real = Path(__file__).resolve().parents[1]
        for name in self.t.INPUTS:
            if name == self.t.TOOL:
                continue
            destination = self.root / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes((self.real / name).read_bytes())
        self.tool = self.root / 'tool'
        self.tool.write_bytes(b'Synthetic tool identity; never execute.\n')
        self.base = self.save(CURRENT)
        self.base_bytes = self.git('show', self.base + ':' + ci.SNAPSHOT).encode()
        revised = {**CURRENT, 'info': {**CURRENT['info'], 'title': 'Reviewed synthetic head'}}
        self.head_bytes = json.dumps(revised).encode()
        self.reports = {
            'raw': [{'id': 'synthetic-break', 'level': 3, 'path': '/api/v1/fixture', 'fingerprint': str(i)} for i in range(5)],
            'normalized': [{'id': 'synthetic-break', 'level': 3, 'path': '/api/v1/fixture', 'fingerprint': str(i)} for i in range(5)],
            'companion': [{'id': 'synthetic-companion', 'location': ['paths', str(i)]} for i in range(54)],
        }
        inputs = self.t.execution_identity(self.root, self.tool)
        self.record = {'schemaVersion': 1, 'adr': '0096', 'baseSha256': self.t.digest(self.base_bytes),
            'headSha256': self.t.digest(self.head_bytes),
            'findings': {k: {'count': len(v), 'sha256': self.t.digest(self.t.canonical_findings(v))} for k, v in self.reports.items()},
            'inputs': inputs}
        decision = (self.real / ADR_PATH).read_text()
        original = self.t.decision_tables('0096', decision.encode())
        replacements = {original['Prior contract'][1]: self.record['baseSha256'],
                        original['Reviewed P03-5 contract'][1]: self.record['headSha256'],
                        # Every input row restates the inputs that exist here, so a legitimate change to a
                        # comparison input cannot break the synthetic decision.
                        **{original[name][0]: inputs[name] for name in self.t.INPUTS}}
        for k, (label, _) in self.t.REPORTS.items():
            # Raw and normalized intentionally have the same complete finding identity.
            replacements[original[label][1]] = self.record['findings'][k]['sha256']
        for old, new in replacements.items():
            decision = decision.replace(old, new)
        self.decision = decision.encode()
        for name, data in [(ADR_PATH, self.decision), (CARRIER_PATH, json.dumps(self.record).encode())]:
            destination = self.root / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(data)
        self.head = self.save(revised)
        self.committed = {name: (self.root / name).read_bytes() for name in self.t.INPUTS if name != self.t.TOOL}
        self.committed.update({ADR_PATH: self.decision, CARRIER_PATH: json.dumps(self.record).encode()})
        self.paths = list(self.committed)
        self.comparison = self.root / 'isolated-comparison'
        self.write_comparison(self.comparison)
        self.before = self.t.execution_identity(self.root, self.tool)
        self.comparison_code = 1
        self.fixture_code = 0
        self.calls = []

    def write_json(self, path, value):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(value))

    def write_metadata(self, output):
        severity = (self.root / 'backend/openapi/policy/severity.txt').read_bytes()
        self.write_json(output / 'policy.json', {'version': self.t.VERSION, 'severity': severity.decode(),
                                                'severitySha256': self.t.digest(severity)})

    def write_comparison(self, output, reports=None):
        self.write_metadata(output)
        for name, (_, file) in self.t.REPORTS.items():
            self.write_json(output / file, (reports or self.reports)[name])
        self.write_json(output / 'result.json', {'rawToolRefused': True, 'policyRefused': True})

    def add_transition(self, adr, base_bytes, head_bytes, label='Reviewed P03-8 contract'):
        """A further Accepted decision and carrier beside the first, for its own exact pair."""
        reports = {
            'raw': [{'id': 'second-break', 'level': 3, 'path': '/api/v1/second', 'fingerprint': str(i)} for i in range(5)],
            'normalized': [{'id': 'second-break', 'level': 3, 'path': '/api/v1/second', 'fingerprint': str(i)} for i in range(5)],
            'companion': [{'id': 'second-companion', 'location': ['paths', str(i)]} for i in range(54)],
        }
        record = {'schemaVersion': 1, 'adr': adr, 'baseSha256': self.t.digest(base_bytes), 'headSha256': self.t.digest(head_bytes),
            'findings': {k: {'count': len(v), 'sha256': self.t.digest(self.t.canonical_findings(v))} for k, v in reports.items()},
            'inputs': self.record['inputs']}
        decision = self.decision.decode()
        replacements = {self.record['baseSha256']: record['baseSha256'], self.record['headSha256']: record['headSha256']}
        for name in self.t.REPORTS:
            replacements[self.record['findings'][name]['sha256']] = record['findings'][name]['sha256']
        # One pass, so a chained pair (the new prior is the old head) cannot rewrite its own output.
        decision = re.sub('|'.join(re.escape(old) for old in replacements), lambda match: replacements[match.group(0)], decision)
        decision = decision.replace('# ADR-0096:', '# ADR-' + adr + ':', 1).replace('Reviewed P03-5 contract', label)
        decision_path = 'docs/decisions/' + adr + '-second-reviewed-transition.md'
        carrier_path = 'backend/openapi/policy/transition-' + adr + '.json'
        self.committed[decision_path] = decision.encode()
        self.committed[carrier_path] = json.dumps(record).encode()
        self.paths += [decision_path, carrier_path]
        return record, reports, decision_path, carrier_path

    def write_controls(self, output):
        self.write_metadata(output)
        cases = json.loads((self.root / 'backend/openapi/policy/fixtures/cases.json').read_text())
        self.write_json(output / 'fixtures.json', [{'name': x['name'], 'breaking': x['breaking'], 'scope': x['scope']} for x in cases])

    def candidate(self):
        return self.t.candidate(self.root, self.committed.get, self.paths,
            self.base_bytes, self.head_bytes, self.tool, self.comparison, self.before)

    def process(self, command, **kwargs):
        if command[0] != sys.executable:
            return REAL_RUN(command, **kwargs)
        self.calls.append(command)
        output = Path(command[command.index('--output') + 1])
        if '--fixtures' in command:
            self.write_controls(output)
            return subprocess.CompletedProcess(command, self.fixture_code)
        self.write_comparison(output)
        return subprocess.CompletedProcess(command, self.comparison_code)

    def run_ci(self, *, name='reports', base=None, head=None):
        output = self.root / name
        with patch.object(sys, 'argv', ['openapi-ci.py', '--base', base or self.base, '--head', head or self.head,
                '--tool', str(self.tool), '--output', str(output)]), patch.object(ci.subprocess, 'run', side_effect=self.process):
            code = ci.main()
        return code, output

    def test_complete_verified_git_transition_preserves_raw_reports_and_records_separate_approval(self):
        code, output = self.run_ci()
        self.assertEqual(0, code)
        approval = json.loads((output / 'approval.json').read_text())
        self.assertEqual(('0096', 'approved-incompatibility', False, False),
                         (approval['adr'], approval['outcome'], approval['compatibility'], approval['runtimeBehaviorVerified']))
        self.assertEqual((self.base, self.head), (approval['baseCommit'], approval['headCommit']))
        self.assertTrue(json.loads((output / 'comparison/result.json').read_text())['policyRefused'])
        self.assertEqual(2, len(self.calls))
        self.assertNotIn('--fixtures', self.calls[0])
        self.assertIn('--fixtures', self.calls[1])

    def test_order_only_changes_are_allowed_but_no_finding_information_is_discarded(self):
        for name, (_, filename) in self.t.REPORTS.items():
            self.write_json(self.comparison / filename, [dict(reversed(list(x.items()))) for x in reversed(self.reports[name])])
        self.assertEqual(self.record, self.candidate())

    def test_same_pair_refuses_added_removed_changed_duplicated_or_extra_field_findings_in_every_channel(self):
        for name, (_, filename) in self.t.REPORTS.items():
            original = self.reports[name]
            variants = [original + [{'id': 'unreviewed'}], original[:-1], original + [original[0]],
                        [{**original[0], 'id': 'different'}, *original[1:]],
                        [{**original[0], 'extra': 'unreviewed'}, *original[1:]]]
            for value in variants:
                with self.subTest(channel=name, value=value[0]):
                    self.write_json(self.comparison / filename, value)
                    with self.assertRaises(ValueError):
                        self.candidate()
            self.write_json(self.comparison / filename, original)

    def test_missing_malformed_nonfinite_duplicate_key_or_nonlist_reports_refuse(self):
        for name, (_, filename) in self.t.REPORTS.items():
            path = self.comparison / filename
            for value in [b'{', b'null', b'{}', b'[{"id":1,"id":2}]', b'[{"level":NaN}]']:
                with self.subTest(channel=name, value=value):
                    path.write_bytes(value)
                    with self.assertRaises(ValueError):
                        self.candidate()
            path.unlink()
            with self.assertRaises(OSError):
                self.candidate()
            self.write_json(path, self.reports[name])

    def test_record_repointing_and_declared_identity_substitution_refuse(self):
        for key in ['baseSha256', 'headSha256', 'inputs', 'findings']:
            altered = self.copy(self.record)
            if key == 'inputs':
                altered[key][self.t.TOOL] = '0' * 64
            elif key == 'findings':
                altered[key]['companion']['sha256'] = '0' * 64
            else:
                changed = b'changed valid snapshot bytes'
                altered[key] = self.t.digest(changed)
                if key == 'baseSha256': self.base_bytes = changed
                else: self.head_bytes = changed
            with self.subTest(key=key):
                self.committed[CARRIER_PATH] = json.dumps(altered).encode()
                with self.assertRaises(ValueError):
                    self.candidate()
            self.base_bytes = self.git('show', self.base + ':' + ci.SNAPSHOT).encode()
            self.head_bytes = self.git('show', self.head + ':' + ci.SNAPSHOT).encode()
        self.committed[CARRIER_PATH] = json.dumps(self.record).encode()

    def test_nonaccepted_or_missing_decisions_and_duplicate_decision_rows_refuse(self):
        for state in ['Proposed', 'Superseded', 'Deprecated', 'Rejected']:
            with self.subTest(state=state):
                self.committed[ADR_PATH] = self.decision.replace(b'\nAccepted\n', ('\n' + state + '\n').encode(), 1)
                with self.assertRaises(ValueError):
                    self.candidate()
        self.committed[ADR_PATH] = self.decision.replace(b'# ADR-0096:', b'# ADR-9999:', 1)
        with self.assertRaises(ValueError):
            self.candidate()
        self.committed[ADR_PATH] = self.decision + ('\n| Raw tool | 5 | `' + self.record['findings']['raw']['sha256'] + '` |\n').encode()
        with self.assertRaises(ValueError):
            self.candidate()
        del self.committed[ADR_PATH]
        with self.assertRaises(ValueError):
            self.candidate()

    def test_carrier_schema_duplicate_keys_unknown_fields_and_extra_files_refuse(self):
        for value in [[], {}, {**self.record, 'unknown': True}, {**self.record, 'schemaVersion': True},
                      {**self.record, 'findings': {**self.record['findings'], 'raw': {'count': True, 'sha256': '0' * 64}}}]:
            self.committed[CARRIER_PATH] = json.dumps(value).encode()
            with self.assertRaises(ValueError):
                self.candidate()
        original = json.dumps(self.record).encode()
        self.committed[CARRIER_PATH] = original[:-1] + b',"adr":"0096"}'
        with self.assertRaises(ValueError):
            self.candidate()
        self.committed[CARRIER_PATH] = original
        self.paths.append('backend/openapi/policy/transition-0097.json')
        with self.assertRaises(ValueError):
            self.candidate()

    def test_changed_reversed_or_missing_carrier_never_approves(self):
        base, head = self.base_bytes, self.head_bytes
        for old, new in [(head, base), (base + b' ', head), (base, head + b' ')]:
            self.base_bytes, self.head_bytes = old, new
            self.assertIsNone(self.candidate())
        self.base_bytes, self.head_bytes = base, head
        # Absent from the tree, so absent from the committed listing too.
        del self.committed[CARRIER_PATH]
        self.paths.remove(CARRIER_PATH)
        self.assertIsNone(self.candidate())

    def test_a_listed_carrier_that_cannot_be_read_refuses_instead_of_meaning_no_approval_needed(self):
        del self.committed[CARRIER_PATH]
        with self.assertRaisesRegex(ValueError, 'missing carrier'):
            self.candidate()

    def test_changed_tool_policy_config_severity_or_fixture_sources_refuse(self):
        for name in self.t.INPUTS:
            path = self.tool if name == self.t.TOOL else self.root / name
            original = path.read_bytes()
            with self.subTest(input=name):
                path.write_bytes(original + b' ')
                with self.assertRaises(ValueError):
                    self.candidate()
            path.write_bytes(original)
        self.committed['scripts/openapi-policy.py'] += b' '
        with self.assertRaises(ValueError):
            self.candidate()

    def test_unavailable_identity_has_one_closed_reason_without_provider_text_or_paths(self):
        for failure in (OSError('PRIVATE-CANARY /private/input'),
                        ValueError('PRIVATE-CANARY invalid provider material')):
            with self.subTest(failure=type(failure).__name__), \
                    patch.object(self.t, 'file_bytes', side_effect=failure), \
                    self.assertRaises(ValueError) as caught:
                self.t.execution_identity(self.root, self.tool)
            self.assertEqual('OpenAPI transition approval refused: execution identity unavailable', str(caught.exception))
            self.assertTrue(caught.exception.__suppress_context__)
        self.tool.unlink()
        with self.assertRaisesRegex(ValueError, '^OpenAPI transition approval refused: execution identity unavailable$'):
            self.run_ci()
        self.assertFalse((self.root / 'reports/approval.json').exists())
        self.assertEqual([], self.calls, 'No comparison executes without identifiable inputs')

    def test_invalid_or_missing_refusal_and_policy_metadata_refuse(self):
        for value in [{'rawToolRefused': True, 'policyRefused': False}, {'rawToolRefused': 1, 'policyRefused': True}, {}]:
            self.write_json(self.comparison / 'result.json', value)
            with self.assertRaises(ValueError):
                self.candidate()
        self.write_comparison(self.comparison)
        self.write_json(self.comparison / 'policy.json', {'version': 'wrong', 'severity': '', 'severitySha256': '0' * 64})
        with self.assertRaises(ValueError):
            self.candidate()

    def test_control_failure_and_same_pair_comparison_failure_cannot_reuse_approval(self):
        for code in [2, -15]:
            self.comparison_code = code
            actual, output = self.run_ci(name='comparison-failed-' + str(code))
            self.assertEqual(code, actual)
            self.assertFalse((output / 'approval.json').exists())
            self.assertEqual(1, len(self.calls)); self.calls.clear()
        self.comparison_code = 1
        self.fixture_code = 2
        actual, output = self.run_ci(name='fixtures-failed')
        self.assertEqual(2, actual)
        self.assertFalse((output / 'approval.json').exists())

    def test_incomplete_duplicate_or_malformed_fresh_control_results_refuse(self):
        controls = self.root / 'fresh-controls'
        self.write_controls(controls)
        path = controls / 'fixtures.json'
        original = json.loads(path.read_text())
        for value in [None, [], original[:-1], [*original[:-1], original[0]],
                      [{**original[0], 'breaking': not original[0]['breaking']}, *original[1:]]]:
            self.write_json(path, value)
            with self.assertRaises(ValueError):
                self.t.validate_controls(self.root, self.tool, controls, self.record)
        path.unlink()
        with self.assertRaises(OSError):
            self.t.validate_controls(self.root, self.tool, controls, self.record)

    def test_bootstrap_cannot_approve_even_when_a_fixture_substitutes_the_known_bytes(self):
        with patch.object(ci, 'snapshot', side_effect=[None, self.head_bytes]), patch.object(ci, 'bootstrap', return_value=self.base_bytes):
            code, output = self.run_ci()
        self.assertEqual(1, code)
        self.assertFalse((output / 'approval.json').exists())
        self.assertEqual(1, len(self.calls))

    def test_failed_comparator_exit_one_with_partial_reports_is_not_completed_incompatibility(self):
        def partial(command, **kwargs):
            if command[0] != sys.executable:
                return REAL_RUN(command, **kwargs)
            output = Path(command[command.index('--output') + 1])
            self.write_metadata(output)
            self.write_json(output / 'raw-tool.json', self.reports['raw'])
            return subprocess.CompletedProcess(command, 1)
        with patch.object(self, 'process', side_effect=partial), self.assertRaises((OSError, ValueError)):
            self.run_ci()
        self.assertFalse((self.root / 'reports/approval.json').exists())

    def test_normal_success_still_uses_no_approval_and_output_must_be_fresh(self):
        self.comparison_code = 0
        code, output = self.run_ci(base=self.head)
        self.assertEqual(0, code)
        self.assertFalse((output / 'approval.json').exists())
        self.assertEqual(1, len(self.calls))
        with self.assertRaises(FileExistsError):
            self.run_ci(base=self.head)

    def test_exact_pair_cannot_claim_normal_success_without_the_reviewed_incompatibility(self):
        self.comparison_code = 0
        with self.assertRaises(ValueError):
            self.run_ci()
        self.assertFalse((self.root / 'reports/approval.json').exists())

    def test_direct_file_and_fixture_policy_modes_never_consume_transition_admission(self):
        spec = importlib.util.spec_from_file_location('unapproved_file_policy', self.real / 'scripts/openapi-policy.py')
        policy = importlib.util.module_from_spec(spec); spec.loader.exec_module(policy)
        for fixture in [False, True]:
            output = self.root / ('direct-fixture' if fixture else 'direct-file')
            arguments = ['policy', '--tool', str(self.tool), '--output', str(output)]
            arguments += ['--fixtures'] if fixture else ['--base', str(self.root / ci.SNAPSHOT), '--head', str(self.root / ci.SNAPSHOT)]
            with patch.object(sys, 'argv', arguments), patch.object(policy.subprocess, 'run', return_value=subprocess.CompletedProcess([], 0, self.t.VERSION)), \
                    patch.object(policy, 'fixtures'), patch.object(policy, 'compare', return_value=True), \
                    patch.object(self.t, 'candidate', side_effect=AssertionError('Forbidden admission path')):
                self.assertEqual(0 if fixture else 1, policy.main())
            self.assertFalse((output / 'approval.json').exists())

    def test_the_policy_script_never_references_the_admission_module_or_an_approval_result(self):
        source = (self.real / 'scripts/openapi-policy.py').read_text()
        for forbidden in ('openapi-transition', 'approval', 'candidate', 'transition'):
            self.assertNotIn(forbidden, source, 'Only the verified-Git wrapper may admit an approval')

    def test_a_refused_comparison_of_an_unapproved_pair_stays_refused(self):
        other = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Unreviewed head'}})
        self.comparison_code = 1
        code, output = self.run_ci(name='unapproved', head=other)
        self.assertEqual(1, code)
        self.assertFalse((output / 'approval.json').exists())
        self.assertEqual(1, len(self.calls), 'No fresh controls run on a path that cannot approve')

    def test_the_wrapper_refuses_approval_when_the_fresh_controls_are_incomplete(self):
        complete = self.write_controls

        def incomplete(output):
            complete(output)
            path = output / 'fixtures.json'
            path.write_text(json.dumps(json.loads(path.read_text())[:-1]))
        with patch.object(self, 'write_controls', side_effect=incomplete), self.assertRaises(ValueError):
            self.run_ci(name='partial-controls')
        self.assertFalse((self.root / 'partial-controls/approval.json').exists())

    def test_a_decision_whose_finding_hash_differs_from_the_carrier_refuses(self):
        self.committed[ADR_PATH] = self.decision.replace(
            self.record['findings']['companion']['sha256'].encode(), self.t.digest(b'another').encode())
        with self.assertRaisesRegex(ValueError, 'finding declaration differs from decision'):
            self.candidate()

    def test_the_identity_captured_before_the_comparison_must_equal_the_one_after(self):
        before = {**self.before, 'scripts/openapi-policy.py': self.t.digest(b'changed during the comparison')}
        with self.assertRaisesRegex(ValueError, 'execution identity mismatch'):
            self.t.candidate(self.root, self.committed.get, self.paths, self.base_bytes, self.head_bytes,
                             self.tool, self.comparison, before)

    def test_admission_reads_the_verified_head_commit_never_the_working_tree(self):
        good = (self.root / CARRIER_PATH).read_bytes()
        (self.root / CARRIER_PATH).write_text('{"not": "a carrier"}')
        code, _ = self.run_ci(name='tampered-tree')
        self.assertEqual(0, code, 'An uncommitted edit cannot withdraw a committed approval')
        (self.root / CARRIER_PATH).write_text('{"not": "a carrier"}')
        bad_head = self.save()
        (self.root / CARRIER_PATH).write_bytes(good)
        with self.assertRaises(ValueError):
            self.run_ci(name='good-tree-bad-head', head=bad_head)
        self.assertFalse((self.root / 'good-tree-bad-head/approval.json').exists())

    def test_two_carriers_each_approve_only_their_own_exact_pair(self):
        base2, head2 = b'second prior snapshot', b'second reviewed snapshot'
        _, reports2, _, _ = self.add_transition('0100', base2, head2)
        self.assertEqual('0096', self.candidate()['adr'])
        self.write_comparison(self.comparison, reports2)
        second = self.t.candidate(self.root, self.committed.get, self.paths, base2, head2, self.tool, self.comparison, self.before)
        self.assertEqual('0100', second['adr'])
        for pair in [(base2, self.head_bytes), (self.base_bytes, head2), (head2, base2)]:
            with self.subTest(pair=pair):
                self.assertIsNone(self.t.candidate(self.root, self.committed.get, self.paths, *pair, self.tool, self.comparison, self.before))

    def compare_second_pair(self, base2, head2, reports2):
        self.write_comparison(self.comparison, reports2)
        try:
            return self.t.candidate(self.root, self.committed.get, self.paths, base2, head2, self.tool, self.comparison, self.before)
        finally:
            self.write_comparison(self.comparison)

    def test_a_malformed_sibling_carrier_refuses_every_approval_even_for_the_other_pair(self):
        record2, _, _, carrier_path = self.add_transition('0100', b'prior', b'reviewed')
        digest = self.t.digest(b'elsewhere')
        variants = {
            'unknown field': {**record2, 'unknown': True},
            'bad schema version': {**record2, 'schemaVersion': 2},
            'bad digest': {**record2, 'baseSha256': 'zz'},
            'record names another adr': {**record2, 'adr': '0099'},
            'extra findings channel': {**record2, 'findings': {**record2['findings'], 'extra': record2['findings']['raw']}},
            'extra finding key': {**record2, 'findings': {**record2['findings'], 'raw': {**record2['findings']['raw'], 'extra': 1}}},
            'extra input': {**record2, 'inputs': {**record2['inputs'], 'extra': digest}},
        }
        for name, value in variants.items():
            with self.subTest(variant=name):
                self.committed[carrier_path] = json.dumps(value).encode()
                with self.assertRaises(ValueError):
                    self.candidate()
        self.committed[carrier_path] = json.dumps(record2).encode()
        self.assertEqual('0096', self.candidate()['adr'])

    def test_a_siblings_decision_binds_only_when_its_own_pair_is_compared(self):
        """A retained decision is history; a later change to it cannot stop unrelated comparisons."""
        base2, head2 = b'prior', b'reviewed'
        record2, reports2, decision_path, carrier_path = self.add_transition('0100', base2, head2)
        carrier, decision = self.committed[carrier_path], self.committed[decision_path]
        original_paths = list(self.paths)
        variants = {
            'not accepted': lambda: self.committed.__setitem__(decision_path, decision.replace(b'\nAccepted\n', b'\nSuperseded by ADR-0101\n', 1)),
            'wrong identity': lambda: self.committed.__setitem__(decision_path, decision.replace(b'# ADR-0100:', b'# ADR-0101:', 1)),
            'repointed digest': lambda: self.committed.__setitem__(carrier_path, json.dumps({**record2, 'baseSha256': self.t.digest(b'elsewhere')}).encode()),
            'decision absent': lambda: self.paths.remove(decision_path),
            'decision ambiguous': lambda: self.paths.append('docs/decisions/0100-duplicate.md'),
            # The bytes exist under the suffixed name too, so only the path grammar can refuse it.
            'decision outside the slug grammar': lambda: (self.paths.__setitem__(self.paths.index(decision_path), decision_path + '.orig'),
                                                          self.committed.__setitem__(decision_path + '.orig', decision)),
            'decision in a folder': lambda: self.paths.__setitem__(self.paths.index(decision_path), 'docs/decisions/0100-a/b.md'),
            'unicode digits': lambda: self.paths.__setitem__(self.paths.index(decision_path), 'docs/decisions/\uff10\uff11\uff10\uff10-second-reviewed-transition.md'),
        }
        for name, break_it in variants.items():
            with self.subTest(variant=name):
                break_it()
                if name == 'repointed digest':
                    # Its pair no longer matches the compared bytes, so it is inert for the other pair.
                    self.assertEqual('0096', self.candidate()['adr'])
                else:
                    self.assertEqual('0096', self.candidate()['adr'])
                    with self.assertRaises(ValueError):
                        self.compare_second_pair(base2, head2, reports2)
                self.committed[carrier_path], self.committed[decision_path] = carrier, decision
                self.committed.pop(decision_path + '.orig', None)
                self.paths[:] = original_paths
        self.assertEqual('0100', self.compare_second_pair(base2, head2, reports2)['adr'])

    def test_one_pair_cannot_be_approved_by_two_carriers(self):
        self.add_transition('0100', self.base_bytes, self.head_bytes)
        with self.assertRaisesRegex(ValueError, 'duplicate transition pair'):
            self.candidate()

    def test_carrier_file_name_must_carry_the_adr_the_record_names(self):
        record2, _, _, carrier_path = self.add_transition('0100', b'prior', b'reviewed')
        self.committed[carrier_path] = json.dumps({**record2, 'adr': '0099'}).encode()
        with self.assertRaisesRegex(ValueError, 'invalid carrier identity'):
            self.candidate()

    def test_unrecognized_transition_carrier_names_refuse(self):
        for name in ['transition-x.json', 'transition-12345.json', 'transition-0100-copy.json', 'sub/transition-0100.json',
                     'transition-0100.json.json', 'transition-\uff10\uff11\uff10\uff10.json', 'transition-0100\u00e9.json']:
            with self.subTest(name=name):
                self.paths.append('backend/openapi/policy/' + name)
                with self.assertRaisesRegex(ValueError, 'unrecognized transition carrier name'):
                    self.candidate()
                self.paths.pop()

    def test_files_named_like_carriers_that_are_not_json_are_inert(self):
        for name in ['transition-0100.json.bak', 'transition-notes.md', 'transition-0100.JSON']:
            with self.subTest(name=name):
                self.paths.append('backend/openapi/policy/' + name)
                self.assertEqual('0096', self.candidate()['adr'])
                self.paths.pop()

    def test_a_decision_must_name_exactly_one_reviewed_contract_row(self):
        for label in ['Reviewed contract', 'Reviewed P3-8 contract', 'Reviewed P03-8 contract extra', 'Reviewed P03-8 Contract']:
            with self.subTest(label=label):
                _, reports2, decision_path, carrier_path = self.add_transition('0100', b'prior', b'reviewed', label=label)
                with self.assertRaisesRegex(ValueError, 'missing/extra decision identity'):
                    self.compare_second_pair(b'prior', b'reviewed', reports2)
                for path in (decision_path, carrier_path):
                    del self.committed[path]
                    self.paths.remove(path)
        for label in ['Reviewed P03-8 contract', 'Reviewed P02d-4 contract', 'Reviewed P09a-3 contract']:
            with self.subTest(label=label):
                _, reports2, decision_path, carrier_path = self.add_transition('0100', b'prior', b'reviewed', label=label)
                self.assertEqual('0100', self.compare_second_pair(b'prior', b'reviewed', reports2)['adr'])
                for path in (decision_path, carrier_path):
                    del self.committed[path]
                    self.paths.remove(path)
        _, reports2, decision_path, _ = self.add_transition('0100', b'prior', b'reviewed')
        extra = '\n| Reviewed P03-9 contract | `abcdef12` | `' + self.t.digest(b'other') + '` |\n'
        self.committed[decision_path] += extra.encode()
        with self.assertRaisesRegex(ValueError, 'missing/extra decision identity'):
            self.compare_second_pair(b'prior', b'reviewed', reports2)

    def test_a_decision_with_an_unknown_hash_row_or_a_changed_input_row_refuses(self):
        extra = '\n| Surprise | `abcdef12` | `' + self.t.digest(b'surprise') + '` |\n'
        self.committed[ADR_PATH] = self.decision + extra.encode()
        with self.assertRaisesRegex(ValueError, 'missing/extra decision identity'):
            self.candidate()
        self.committed[ADR_PATH] = self.decision
        # The carrier's inputs still equal the real execution identity; only the decision differs.
        name = 'backend/openapi/policy/severity.txt'
        changed = self.decision.replace(self.record['inputs'][name].encode(), self.t.digest(b'another severity').encode())
        self.assertNotEqual(self.decision, changed)
        self.committed[ADR_PATH] = changed
        with self.assertRaisesRegex(ValueError, 'input declaration differs from decision'):
            self.candidate()

    def test_finding_counts_must_be_plain_positive_integers(self):
        for old, new in [('| Raw tool | 5 |', '| Raw tool | 05 |'), ('| Raw tool | 5 |', '| Raw tool | 0 |'),
                         ('| Companion policy | 54 |', '| Companion policy | 054 |'), ('| Raw tool | 5 |', '| Raw tool | +5 |')]:
            with self.subTest(change=new):
                self.assertIn(old.encode(), self.decision)
                self.committed[ADR_PATH] = self.decision.replace(old.encode(), new.encode(), 1)
                with self.assertRaises(ValueError):
                    self.candidate()
        self.committed[ADR_PATH] = self.decision

    def test_a_repeated_pair_refuses_even_when_the_repetition_is_not_the_compared_pair(self):
        self.add_transition('0100', b'prior', b'reviewed')
        self.add_transition('0101', b'prior', b'reviewed')
        with self.assertRaisesRegex(ValueError, 'duplicate transition pair'):
            self.candidate()

    def test_chained_transitions_each_approve_only_their_own_pair(self):
        """The second transition starts where the first ended, as ADR-0100 follows ADR-0096."""
        head2 = b'chained next snapshot'
        _, reports2, _, _ = self.add_transition('0100', self.head_bytes, head2)
        self.assertEqual('0096', self.candidate()['adr'])
        self.assertEqual('0100', self.compare_second_pair(self.head_bytes, head2, reports2)['adr'])

    def test_the_real_decisions_and_their_real_carriers_bind_together(self):
        carriers = sorted((self.real / 'backend/openapi/policy').glob('transition-*.json'))
        self.assertTrue(carriers)
        for carrier in carriers:
            adr = carrier.name[len('transition-'):-len('.json')]
            with self.subTest(carrier=carrier.name):
                listing = [str(path.relative_to(self.real)) for path in (self.real / 'docs/decisions').glob('*.md')]
                decision = self.t.decision_path(adr, listing)
                record = self.t.load_carrier(adr, carrier.read_bytes())
                self.t.bind(record, self.t.decision_tables(adr, (self.real / decision).read_bytes()))

    def test_non_ascii_carrier_names_reach_the_name_check_through_real_git(self):
        (self.root / 'backend/openapi/policy/transition-0100\u00e9.json').write_text('{}')
        head = self.save()
        with self.assertRaisesRegex(ValueError, 'unrecognized transition carrier name'):
            self.run_ci(name='non-ascii-carrier', head=head)
        self.assertFalse((self.root / 'non-ascii-carrier/approval.json').exists())

    def test_wrapper_records_the_adr_of_the_carrier_that_approved_the_pair(self):
        prior = {**CURRENT, 'info': {**CURRENT['info'], 'title': 'Second prior'}}
        reviewed = {**CURRENT, 'info': {**CURRENT['info'], 'title': 'Second reviewed'}}
        record2, reports2, decision_path, carrier_path = self.add_transition(
            '0100', json.dumps(prior).encode(), json.dumps(reviewed).encode())
        for path in (decision_path, carrier_path):
            (self.root / path).write_bytes(self.committed[path])
        base_commit, head_commit = self.save(prior), self.save(reviewed)
        self.reports = reports2
        code, output = self.run_ci(name='second-pair', base=base_commit, head=head_commit)
        self.assertEqual(0, code)
        approval = json.loads((output / 'approval.json').read_text())
        self.assertEqual(('0100', record2['baseSha256'], record2['headSha256']),
                         (approval['adr'], approval['baseSha256'], approval['headSha256']))
        self.assertEqual(2, len(self.calls))


    def test_a_git_replace_ref_cannot_substitute_other_bytes_for_the_real_head(self):
        """A pull request's own scripts run before the gate; they can plant refs/replace/* to swap a tree."""
        unreviewed = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Unreviewed head'}})
        # The replacement is the approved head: with replace refs honoured, git would serve its bytes for `unreviewed`.
        self.git('replace', unreviewed, self.head)
        self.comparison_code = 1
        code, output = self.run_ci(name='replaced', head=unreviewed)
        self.assertEqual(1, code)
        self.assertFalse((output / 'approval.json').exists())
        recorded = json.loads((output / 'commits.json').read_text())
        self.assertNotEqual(self.t.digest(self.head_bytes), recorded['headSpecSha256'], 'the real head bytes were compared')

    def test_the_head_snapshot_is_read_from_the_commit_not_the_working_tree(self):
        approved = (self.root / ci.SNAPSHOT).read_bytes()
        unreviewed = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Unreviewed head'}})
        (self.root / ci.SNAPSHOT).write_bytes(approved)  # the tree holds the approved bytes, the commit does not
        self.comparison_code = 1
        code, output = self.run_ci(name='tree-versus-commit', head=unreviewed)
        self.assertEqual(1, code)
        self.assertFalse((output / 'approval.json').exists())

    def test_the_comparator_runs_isolated_so_a_pull_request_cannot_shadow_the_standard_library(self):
        self.run_ci()
        self.assertEqual(2, len(self.calls))
        for command in self.calls:
            self.assertEqual('-I', command[1], 'every comparator invocation is isolated')

    def test_every_python_step_of_the_openapi_job_is_isolated(self):
        workflow = (self.real / '.github/workflows/ci.yml').read_text()
        job = re.search(r'(?ms)^  openapi-diff:\n.*?(?=^  public-demo:\n)', workflow)
        self.assertIsNotNone(job)
        invocations = re.findall(r'python3 (\S+) ?(\S*)', job.group(0))
        self.assertGreaterEqual(len(invocations), 4)
        for first, second in invocations:
            self.assertEqual(('-I', 'scripts/'), (first, second[:8]), 'an unisolated script lets scripts/json.py shadow the standard library')

    def test_the_isolation_flag_really_ignores_a_shadowing_module_beside_the_script(self):
        with tempfile.TemporaryDirectory(prefix='learnstack-shadow-') as directory:
            (Path(directory) / 'json.py').write_text('SHADOWED = True\n')
            (Path(directory) / 'main.py').write_text('import json\nprint("shadowed" if hasattr(json, "SHADOWED") else "standard")\n')
            plain = REAL_RUN([sys.executable, str(Path(directory) / 'main.py')], capture_output=True, text=True, cwd=directory)
            isolated = REAL_RUN([sys.executable, '-I', str(Path(directory) / 'main.py')], capture_output=True, text=True, cwd=directory)
        self.assertEqual('shadowed', plain.stdout.strip(), 'the premise: an unisolated run is shadowed')
        self.assertEqual('standard', isolated.stdout.strip())

    def test_a_sibling_carrier_with_invalid_values_refuses_every_approval(self):
        record2, _, _, carrier_path = self.add_transition('0100', b'prior', b'reviewed')
        raw = record2['findings']['raw']
        variants = {
            'negative count': {**record2, 'findings': {**record2['findings'], 'raw': {**raw, 'count': -1}}},
            'zero count': {**record2, 'findings': {**record2['findings'], 'raw': {**raw, 'count': 0}}},
            'string count': {**record2, 'findings': {**record2['findings'], 'raw': {**raw, 'count': '5'}}},
            'bad sha256': {**record2, 'findings': {**record2['findings'], 'raw': {**raw, 'sha256': 'xyz'}}},
            'non-hex input': {**record2, 'inputs': {**record2['inputs'], 'scripts/openapi-policy.py': 'xyz'}},
            'non-string input': {**record2, 'inputs': {**record2['inputs'], 'scripts/openapi-policy.py': 5}},
        }
        for name, value in variants.items():
            with self.subTest(variant=name):
                self.committed[carrier_path] = json.dumps(value).encode()
                with self.assertRaises(ValueError):
                    self.candidate()
        self.committed[carrier_path] = json.dumps(record2).encode()
        self.assertEqual('0096', self.candidate()['adr'])

    def test_a_carrier_recorded_at_the_base_cannot_be_removed_or_rewritten(self):
        original = self.committed[CARRIER_PATH]
        def approve(): return self.t.candidate(self.root, self.committed.get, self.paths, self.base_bytes, self.head_bytes,
                                               self.tool, self.comparison, self.before, {CARRIER_PATH: original})
        self.assertEqual('0096', approve()['adr'], 'unchanged, the carrier still approves its own pair')
        self.committed[CARRIER_PATH] = original + b' '
        with self.assertRaisesRegex(ValueError, 'recorded at the base is missing or changed'):
            approve()
        self.committed[CARRIER_PATH] = original
        del self.committed[CARRIER_PATH]
        self.paths.remove(CARRIER_PATH)
        with self.assertRaisesRegex(ValueError, 'recorded at the base is missing or changed'):
            approve()

    def test_the_wrapper_refuses_a_head_that_deletes_a_carrier_the_base_holds(self):
        (self.root / CARRIER_PATH).unlink()
        removed = self.save({**CURRENT, 'info': {**CURRENT['info'], 'title': 'Head without the carrier'}})
        self.comparison_code = 1
        # The base is the commit that still holds the carrier; the pair would otherwise be approvable again elsewhere.
        with self.assertRaisesRegex(ValueError, 'recorded at the base is missing or changed'):
            self.run_ci(name='deleted-carrier', base=self.head, head=removed)
        self.assertFalse((self.root / 'deleted-carrier/approval.json').exists())


class CommandLineControls(unittest.TestCase):
    def test_a_gate_failure_exits_two_with_the_closed_message(self):
        with tempfile.TemporaryDirectory(prefix='learnstack-openapi-cli-') as output:
            result = REAL_RUN([sys.executable, str(Path(__file__).with_name('openapi-ci.py')), '--base', 'HEAD', '--head', 'HEAD',
                '--tool', str(Path(output) / 'missing-tool'), '--output', str(Path(output) / 'reports')],
                capture_output=True, text=True)
        self.assertEqual(2, result.returncode)
        self.assertTrue(result.stderr.startswith('OpenAPI CI failed: '), result.stderr)


if __name__ == '__main__':
    unittest.main()
