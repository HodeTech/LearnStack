#!/usr/bin/env python3
"""Exercise the parser CI uses, including real Accepted ADR delivery banners."""
import importlib.util
from itertools import takewhile
from pathlib import Path
import subprocess
import os
import tempfile
import textwrap
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = Path(__file__).with_name('adr-status.py')
SPEC = importlib.util.spec_from_file_location('adr_status', SCRIPT)
status = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(status)


class LifecycleTests(unittest.TestCase):
    def test_lifecycle_survives_banners_and_prose_suffixes(self):
        for value in ('Proposed', 'Accepted', 'Superseded', 'Deprecated'):
            with self.subTest(value=value):
                source = '# ADR\n\n## Status\n\n> Accepted banner, not a decision\n\n' + value + ' — historical prose\n\n## Context\nAccepted elsewhere\n'
                self.assertEqual(value, status.lifecycle(source))

    def test_bold_superseded_status_is_not_accepted_original_decision(self):
        self.assertEqual('Superseded', status.lifecycle('## Status\n**Superseded by ADR-0018**\n## Original Decision\nAccepted\n'))

    def test_missing_or_ambiguous_lifecycle_fails_closed(self):
        for source in ('', '## Status\n> Accepted\n## Context\nAccepted\n', '## Status\nAccepted\nProposed\n', '## Status\nAccepted\n## Status\nAccepted\n', '## Status\n```\nAccepted\n```\n'):
            with self.subTest(source=source):
                with self.assertRaises(ValueError):
                    status.lifecycle(source)

    def test_real_banner_records_are_accepted_and_all_records_parse(self):
        for file in sorted((ROOT / 'docs/decisions').glob('[0-9]*.md')):
            with self.subTest(file=file.name):
                value = status.lifecycle(file.read_text())
                if file.name.startswith(('0050-', '0051-', '0052-')):
                    self.assertEqual('Accepted', value)

    def test_status_history_and_disclosure_are_independent(self):
        base = '## Status\nAccepted\n**Date:** 2026-01-01\n## Decision\nSee [rule](old.md).\n'
        note = '### Amendment 1 — History (2026-12-29)\nNote.\n'
        status.check_record(base, base + note)
        status.check_record(base, base.replace('old.md', 'new.md'))
        status.check_record(base, base.replace('Accepted', 'Deprecated') + note)
        for current in (None, base.replace('Accepted', 'Proposed') + note,
                        base.replace('Accepted', 'Accepted — edit') + note,
                        base.replace('Accepted', 'Superseded') + note,
                        base.replace('**Date:**', '> delivered\n**Date:**') + note,
                        base + '## Amendments\n', base + '```markdown\n' + note + '```\n',
                        base + note.replace('12-29', '02-30')):
            with self.subTest(current=current), self.assertRaises(ValueError):
                status.check_record(base, current)

    def test_only_link_targets_move_freely_in_status_and_prose(self):
        base = '## Status\nAccepted\nSee [`file`](a.md).\n## Context\n`x` [text](a.md) `[example](b.md)`'
        status.check_record(base, base.replace('a.md', 'new.md'))
        for token in ('file', 'text', 'b.md'):
            current = base.replace(token, 'other')
            with self.subTest(token=token), self.assertRaises(ValueError):
                status.check_record(base, current)

    def test_new_entry_requires_new_number_and_body_and_preserves_retired_records(self):
        base = next((ROOT / 'docs/decisions').glob('0048-*.md')).read_text()
        note = '\n### Amendment 3 — Disclosure (2026-12-29)\nExplanation.\n'
        status.check_record(base, base.replace('## References', note + '## References'))
        with self.assertRaisesRegex(ValueError, 'before References'):
            status.check_record(base, base + note)
        for text in ('## Status\nSuperseded\n', base.replace('Amendment 1 —', 'Amendment 1 — Edited'),
                     base + note.replace('Explanation.', '<!-- TBD -->'),
                     base + note.replace('Explanation.', ''), base + note.replace('3 —', '1 —')):
            with self.assertRaises(ValueError):
                status.check_record(base, text)

    def test_existing_bodies_require_explicit_correction_and_legacy_position_is_retained(self):
        first = '### Amendment 1 — Original (2026-10-01)\nOld [text](a.md).\n'
        note = '### Amendment 2 — Disclosure (2026-12-29)\nExplanation.\n'
        base = '## Status\nAccepted\n## Decision\nPolicy.\n## References\n' + first
        status.check_record(base, base + note)
        status.check_record(base, base.replace('a.md', 'new.md') + note)
        for change in ('', 'Unrelated.\n'):
            current = base.replace('Old [text](a.md).\n', change) + note
            with self.assertRaisesRegex(ValueError, 'previous amendment'):
                status.check_record(base, current)
        status.check_record(base, base.replace('Old', 'Updated') + note + 'Corrects Amendment 1.\n')
        for invalid in ('Corrects Amendment 10.\n', '<!-- Amendment 1 -->\n', '```\nAmendment 1\n```\n'):
            current = base.replace('Old', 'Updated') + note + invalid
            with self.subTest(invalid=invalid), self.assertRaisesRegex(ValueError, 'previous amendment'):
                status.check_record(base, current)

    def test_another_decisions_amendment_does_not_identify_a_local_correction(self):
        base = '## Status\nAccepted\n## Amendments\n### Amendment 1 — History (2026-10-01)\nOld.\n'
        updated = base.replace('Old.', 'Updated.') + '### Amendment 2 — Correction (2026-12-30)\n'
        path = 'docs/decisions/0024-api-versioning-policy.md'
        with self.assertRaisesRegex(ValueError, 'previous amendment'):
            status.check_record(base, updated + 'See [ADR-0041 Amendment 1](0041-other.md).\n', path)
        status.check_record(base, updated + 'Corrects ADR-0024 Amendment 1.\n', path)

    def test_a_date_cannot_disambiguate_two_legacy_amendments(self):
        first = '2026-05-19 — First entry'
        second = '2026-05-19 — Second entry (detail)'
        base = ('## Status\nAccepted\n## Decision\nPolicy.\n## Amendments\n'
                f'### {first}\nFirst.\n### {second}\nSecond.\n')
        updated = base.replace('Second.\n', 'Corrected.\n') + '### Amendment 1 — Correction (2026-12-30)\n'
        for reference in ('2026-05-19', first):
            with self.subTest(reference=reference), self.assertRaisesRegex(ValueError, 'previous amendment'):
                status.check_record(base, updated + f'Corrects {reference}.\n')
        status.check_record(base, updated + f'Corrects {second}.\n')

    def test_multiline_comments_cannot_join_heading_fragments(self):
        self.assertEqual([], status.amendment_entries(
            '### Amend<!-- hidden\nsecond -->ment 1 — Fabricated (2026-12-30)\nNothing.\n'))

    def test_unclosed_comments_and_mixed_tick_lengths(self):
        self.assertEqual("a\n \n", status.without_comments("a<!--b\nc--> <!--\nunfinished"))
        ticks = chr(96)
        literal = ticks * 2 + 'example ' + ticks + ' [a](b)' + ticks * 2
        self.assertEqual(literal + ' [c](LINK)', status.normalize_line(literal + ' [c](d)'))
        self.assertEqual(ticks * 10000, status.normalize_line(ticks * 10000))

    def test_legacy_date_heading_cannot_be_reused_as_disclosure(self):
        base = next((ROOT / 'docs/decisions').glob('0013-*.md')).read_text()
        current = (base.replace('### 2026-05-19 — Tenant-defined block keys per ADR-0018',
                                                   '### Amendment 1 — Replacement (2026-12-29)'))
        with self.assertRaisesRegex(ValueError, 'preserve amendment headings'):
            status.check_record(base, current)

    def test_retired_successor_is_part_of_the_lifecycle(self):
        base = next((ROOT / 'docs/decisions').glob('0048-*.md')).read_text()
        current = (base.replace('(0050-publication-and-course-content-access.md)',
                                                   '(0112-decision-record-lifecycle.md)'))
        with self.assertRaisesRegex(ValueError, 'lifecycle declaration'):
            status.check_record(base, current)

    def test_only_accepted_decisions_can_be_retired(self):
        for before in (None, '## Status\nProposed\n'):
            for state in ('Superseded', 'Superseded by [ADR-0002](0002-next.md)', 'Deprecated'):
                with self.subTest(before=before, state=state), self.assertRaisesRegex(ValueError, 'only an accepted'):
                    status.check_record(before, '## Status\n' + state + '\n## Context\nOld.\n'
                                        '### Amendment 1 — Retirement (2026-12-30)\nReplaced.\n')

    def test_cli_requires_an_accepted_successor_and_new_disclosure(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            env = {k: v for k, v in os.environ.items() if not k.startswith('GIT_')}
            env.update(GIT_CONFIG_GLOBAL=os.devnull, GIT_CONFIG_NOSYSTEM='1')

            def git(*args):
                return subprocess.check_output(['git', '-c', 'core.hooksPath=/dev/null', *args],
                                               cwd=root, env=env, text=True).strip()

            git('init', '-q')
            git('config', 'user.name', 'ADR fixture')
            git('config', 'user.email', 'fixture@example.invalid')
            folder = root / 'docs/decisions'
            folder.mkdir(parents=True)
            accepted = '## Status\nAccepted\n## Decision\nOriginal.\n'
            proposed = '## Status\nProposed\n## Decision\nDraft.\n'
            retired = '## Status\nSuperseded by [ADR-0002](0002-next.md)\n## Decision\nOriginal.\n'
            note = '### Amendment 1 — Replacement (2026-12-30)\nFollow the successor.\n'
            for name, body in [('0001-old', accepted), ('0002-next', accepted), ('0003-draft', proposed)]:
                (folder / (name + '.md')).write_text(body)
            git('add', '.')
            git('commit', '-qm', 'Base')
            base = git('rev-parse', 'HEAD')
            for name, body, expected in [
                ('0004-new', '## Status\nSuperseded\n', 1),
                ('0003-draft', '## Status\nSuperseded\n', 1),
                ('0001-old', retired, 1),
                ('0001-old', retired.replace('0002-next', '0002-absent') + note, 1),
                ('0001-old', retired.replace('0002', '0003').replace('next', 'draft') + note, 1),
                ('0001-old', retired + note, 0),
            ]:
                with self.subTest(name=name, body=body):
                    (folder / (name + '.md')).write_text(body)
                    git('add', '.')
                    git('commit', '-qm', 'Transition')
                    check = subprocess.run([sys.executable, str(SCRIPT), '--check', base],
                                           cwd=root, env=env, capture_output=True, text=True)
                    self.assertEqual(expected, check.returncode, check.stdout + check.stderr)
                    self.assertIn('UNDISCLOSED:' if expected else 'disclosure: clean.', check.stdout)
                    git('restore', '--source', base, '--staged', '--worktree', '.')

    def test_successor_number_and_path_must_match(self):
        base = '## Status\nAccepted\n## Context\nExample.\n'
        for path in ('template.md', '0041-wrong.md', '0001-self.md', '0001-missing.md'):
            current = (base.replace('Accepted', f'Superseded by [ADR-0001]({path})')
                                    + '### Amendment 1 — Disclosure (2026-12-29)\nNote.')
            with self.subTest(path=path), self.assertRaises(ValueError):
                status.check_record(base, current,
                                    'docs/decisions/0001-self.md', {'docs/decisions/0001-self.md'})

    def test_only_real_sections_count_at_acceptance(self):
        decision = ('## Status\nAccepted\n**Date:** 2026-01-01\n**Accepted:** 2026-01-02\n'
                    '**Deciders:** Team\n## Decision Drivers\nA.\n## Considered Options\nB.\n'
                    '## Decision\nC.\n## Context\nD.\n## Consequences\nE.\n')
        for previous in (None, '## Status\nProposed\n'):
            status.check_record(previous, decision)
            current = (decision.replace('## Decision Drivers',
                                    '**Implementation:** Shipped today\n## Decision Drivers'))
            with self.assertRaisesRegex(ValueError, 'metadata'):
                status.check_record(previous, current)
            current = decision.replace('C.', '<!-- an empty section -->')
            with self.assertRaisesRegex(ValueError, 'Decision'):
                status.check_record(previous, current)
            current = decision.replace('\nAccepted\n', '\n<!--\nAccepted\n-->\n')
            with self.assertRaises(ValueError):
                status.check_record(previous, current)
            for invalid in ('**Deciders:** Team', '**Date:** 2026-01-01', '**Accepted:** 2026-01-02'):
                current = decision.replace(invalid, '')
                with self.assertRaises(ValueError):
                    status.check_record(previous, current)
            current = decision.replace('## Decision Drivers', '> Delivered\n## Decision Drivers')
            with self.assertRaises(ValueError):
                status.check_record(previous, current)
            current = decision.replace('D.', '')
            with self.assertRaisesRegex(ValueError, 'Context'):
                status.check_record(previous, current)
            current = decision.replace('## Context', '~~~\n## Context\n~~~')
            with self.assertRaisesRegex(ValueError, 'Context'):
                status.check_record(previous, current)

    def test_legacy_standalone_date_is_immutable(self):
        base = next((ROOT / 'docs/decisions').glob('0015-*.md')).read_text()
        current = (base.replace('2026-05-18', '2026-05-19')
                                + '\n### Amendment 50 — Change (2026-12-29)\nExplanation.')
        with self.assertRaisesRegex(ValueError, 'standalone metadata'):
            status.check_record(base, current)

    def test_actual_cli_consumes_a_large_input_without_early_exit(self):
        source = '## Status\n> delivery banner\n\nAccepted\n## Context\n' + 'context\n' * 100000
        result = subprocess.run([sys.executable, str(SCRIPT)], input=source, capture_output=True, text=True)
        self.assertEqual((0, 'Accepted\n', ''), (result.returncode, result.stdout, result.stderr))
        refused = subprocess.run([sys.executable, str(SCRIPT)], input='## Status\n> Accepted\n', capture_output=True, text=True)
        self.assertEqual(1, refused.returncode)

    def test_actual_workflow_refuses_undisclosed_banner_record_changes(self):
        workflow = (ROOT / '.github/workflows/ci.yml').read_text()
        block = workflow.split('      - name: Accepted ADR disclosure\n', 1)[1]
        lines = block.split('        run: |\n', 1)[1].splitlines(keepends=True)
        body = takewhile(lambda line: not line.strip() or line.startswith('          '), lines)
        script = 'set -euo pipefail\n' + textwrap.dedent(''.join(body))
        with tempfile.TemporaryDirectory(prefix='learnstack-adr-disclosure-') as directory:
            root = Path(directory)
            (root / 'scripts').mkdir()
            (root / 'scripts/adr-status.py').write_text(SCRIPT.read_text())
            record = root / 'docs/decisions/0052-fixture.md'
            record.parent.mkdir(parents=True)
            git_env = {key: value for key, value in os.environ.items() if not key.startswith('GIT_')}
            def git(*args):
                return subprocess.check_output(['git', *args], cwd=root, env=git_env, text=True).strip()
            git('init', '-q')
            git('config', 'user.name', 'ADR fixture')
            git('config', 'user.email', 'fixture@example.invalid')
            git('-c', 'core.hooksPath=/dev/null', 'commit', '--allow-empty', '-qm', 'Before decision')
            parent = git('rev-parse', 'HEAD')
            record.write_text('## Status\n> Delivery banner\n\nAccepted\n## Decision\nOriginal.\n')
            git('add', '.')
            git('-c', 'core.hooksPath=/dev/null', 'commit', '-qm', 'Fixture base')
            base = git('rev-parse', 'HEAD')
            # A squash on the target has already accepted the same old-format ADR.
            # Comparing only to the common ancestor would treat it as a new ADR.
            target = git('commit-tree', git('write-tree'), '-p', parent, '-m', 'Squashed decision')
            accepted = subprocess.run([sys.executable, str(SCRIPT), '--check', target], cwd=root,
                                      env=git_env, capture_output=True, text=True)
            self.assertEqual(0, accepted.returncode, accepted.stderr)
            record.write_text(record.read_text().replace('Original.', 'Changed.'))
            git('add', '.')
            git('-c', 'core.hooksPath=/dev/null', 'commit', '-qm', 'Fixture edit')
            edited = subprocess.run([sys.executable, str(SCRIPT), '--check', target], cwd=root,
                                    env=git_env, capture_output=True, text=True)
            self.assertIn('missing new dated amendment', edited.stdout)
            self.assertEqual(1, edited.returncode)
            env = {**git_env, 'EVENT_NAME': 'push', 'PUSH_BEFORE_SHA': base}
            result = subprocess.run(['bash', '-c', script], cwd=root, env=env, capture_output=True, text=True)
            self.assertEqual(1, result.returncode)
            self.assertIn('UNDISCLOSED: docs/decisions/0052-fixture.md', result.stdout)
            record.write_text(record.read_text() + '\n## Amendment 1 — Disclosure (2026-10-09)\nFixture note.\n')
            git('add', '.')
            git('-c', 'core.hooksPath=/dev/null', 'commit', '-qm', 'Fixture disclosure')
            result = subprocess.run(['bash', '-c', script], cwd=root, env=env, capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertIn('Accepted ADR disclosure: clean.', result.stdout)
            # The real shell owner must not convert a missing comparison into
            # a clean result. Manual runs use their required explicit base.
            for event, values in (
                    ('push', {'PUSH_BEFORE_SHA': 'f' * 40}),
                    ('push', {'PUSH_BEFORE_SHA': ''}),
                    ('pull_request', {'PR_BASE_SHA': 'f' * 40}),
                    ('workflow_dispatch', {'MANUAL_BASE_REF': 'missing-base'})):
                with self.subTest(event=event, values=values):
                    refused = subprocess.run(['bash', '-c', script], cwd=root,
                        env={**env, 'EVENT_NAME': event, **values}, capture_output=True, text=True)
                    self.assertEqual(1, refused.returncode)
                    self.assertIn('::error::ADR comparison base does not resolve.', refused.stdout)
            for event, values in (
                    ('push', {'PUSH_BEFORE_SHA': '0' * 40}),
                    ('pull_request', {'PR_BASE_SHA': base}),
                    ('workflow_dispatch', {'MANUAL_BASE_REF': base})):
                with self.subTest(event=event):
                    accepted = subprocess.run(['bash', '-c', script], cwd=root,
                        env={**env, 'EVENT_NAME': event, **values}, capture_output=True, text=True)
                    self.assertEqual(0, accepted.returncode, accepted.stderr)
                    self.assertIn('Accepted ADR disclosure: clean.', accepted.stdout)
            unrelated = git('commit-tree', git('write-tree'), '-m', 'Unrelated fixture')
            refused = subprocess.run(['bash', '-c', script], cwd=root,
                env={**env, 'PUSH_BEFORE_SHA': unrelated}, capture_output=True, text=True)
            self.assertNotEqual(0, refused.returncode)
            self.assertNotIn('Accepted ADR disclosure: clean.', refused.stdout)

    def test_workflow_uses_the_tested_parser_for_base_status(self):
        workflow = (ROOT / '.github/workflows/ci.yml').read_text()
        self.assertIn('python3 scripts/test-adr-status.py', workflow)
        self.assertIn('python3 scripts/adr-status.py --check', workflow)
        self.assertNotIn("want && NF { print; exit }", workflow)


if __name__ == '__main__':
    unittest.main()
