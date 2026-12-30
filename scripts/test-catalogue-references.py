#!/usr/bin/env python3
"""Positive controls and planted reference failures for Standard 21."""
from importlib import import_module
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

catalogue = import_module('catalogue-references')
SUITE = Path('backend/tests/LearnStack.Tests.Integration')
RULE = '#### `Tenant_Is_Present`\n\n- **Status:** **Implemented** in `TenantTests`.\n'
SOURCE = """public sealed partial class TenantTests
{
    [Fact]
    public async Task Tenant_Is_Present() { }
    public void Helper() { }
}
"""


class CatalogueReferences(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.write(catalogue.CATALOGUE, RULE)
        self.write(SUITE / 'TenantTests.cs', SOURCE)

    def write(self, location, source):
        path = self.root / location
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(source, encoding='utf-8')

    def check(self):
        return '\n'.join(catalogue.audit(self.root))

    def test_method_must_belong_to_the_named_owner(self):
        self.assertEqual('', self.check())
        self.write(SUITE / 'OtherTests.cs', SOURCE.replace('TenantTests', 'OtherTests'))
        self.write(SUITE / 'TenantTests.cs', SOURCE.replace('Is_Present', 'Was_Renamed'))
        self.assertIn('Tenant_Is_Present', self.check())
        (self.root / SUITE / 'TenantTests.cs').unlink()
        self.assertIn('unknown xUnit test class TenantTests', self.check())

    def test_each_method_in_a_shared_heading_requires_coverage(self):
        self.write(catalogue.CATALOGUE, RULE.replace('`Tenant_Is_Present`',
                   '`Tenant_Is_Present` / `Missing_Second` / `Missing_Third`'))
        self.assertIn('Missing_Second', self.check())
        self.assertIn('Missing_Third', self.check())

    def test_companion_cannot_replace_explicit_primary(self):
        self.write(catalogue.CATALOGUE, RULE.replace('`TenantTests`',
                   '`TenantTests.Tenant_Is_Present` and `HttpTests.Other_Proof`'))
        self.write(SUITE / 'HttpTests.cs', SOURCE.replace('TenantTests', 'HttpTests')
                   .replace('Tenant_Is_Present', 'Other_Proof'))
        self.assertEqual('', self.check())
        self.write(SUITE / 'TenantTests.cs', SOURCE.replace('Is_Present', 'Was_Renamed'))
        self.assertIn('unknown xUnit test method TenantTests.Tenant_Is_Present', self.check())

    def test_both_explicit_owners_must_cover_the_method(self):
        self.write(catalogue.CATALOGUE, RULE.replace('`TenantTests`',
                   '`TenantTests.Tenant_Is_Present` and `HttpTests.Tenant_Is_Present`'))
        other = SOURCE.replace('TenantTests', 'HttpTests')
        self.write(SUITE / 'HttpTests.cs', other)
        self.assertEqual('', self.check())
        self.write(SUITE / 'HttpTests.cs', other.replace('Is_Present', 'Was_Renamed'))
        self.assertIn('unknown xUnit test method HttpTests.Tenant_Is_Present', self.check())

    def test_partial_entry_requires_real_witnesses_including_across_partial_classes(self):
        self.write(SUITE / 'TenantTests.Extra.cs', """public sealed partial class TenantTests
{
    [Theory]
    [InlineData(true)]
    public void Additional_Witness(bool input) { }
}
""")
        entry = RULE.replace('Implemented', 'Partial').replace(
            '`TenantTests`', '`TenantTests.Tenant_Is_Present` and\n  `TenantTests.Additional_Witness`')
        self.write(catalogue.CATALOGUE, entry)
        self.assertEqual('', self.check())
        self.write(catalogue.CATALOGUE, entry.replace('Additional_Witness', 'Helper'))
        self.assertIn('unknown xUnit test method TenantTests.Helper', self.check())

    def test_test_paths_must_exist_and_stay_in_the_repository(self):
        for path in ('scripts/test-demo.py', 'frontend/apps/web/src/demo.test.tsx'):
            with self.subTest(path=path):
                self.write(catalogue.CATALOGUE, RULE.replace('TenantTests', path))
                self.assertIn('missing test file', self.check())
                self.write(path, '')
                self.assertEqual('', self.check())
        self.write(catalogue.CATALOGUE, RULE.replace('TenantTests', 'frontend/../frontend/apps/web/src/demo.test.tsx'))
        self.assertIn('missing test file', self.check())

    def test_registered_and_backfill_rules_do_not_need_owners(self):
        self.write(catalogue.CATALOGUE, RULE + """
#### `Future_Rule`

- **Status:** **Registered**.

| `Later_Rule` | Waiting for a trigger |
""")
        self.write('docs/standards/example.md', '`Future_Rule` and `Later_Rule`')
        self.assertEqual('', self.check())

    def test_historical_spellings_allowed_only_in_decisions(self):
        self.write(catalogue.CATALOGUE, RULE + """
## Canonical names and superseded spellings

| `Earlier_Name` | `Tenant_Is_Present` |

## How to add an entry
""")
        self.write('docs/decisions/example.md', '`Earlier_Name` and `Tenant_Is_Present`')
        self.assertEqual('', self.check())
        self.write('docs/standards/example.md', '`Earlier_Name`')
        self.assertIn('unknown catalogue rule Earlier_Name', self.check())

    def test_history_cannot_replace_a_qualified_companion_or_validate_its_owner(self):
        self.write(SUITE / 'HttpTests.cs', SOURCE.replace('TenantTests', 'HttpTests')
                   .replace('Tenant_Is_Present', 'Current_Proof'))
        self.write('docs/decisions/example.md', '`Earlier_Proof` and `Current_Proof`')
        text = """## Implementation status

- `HttpTests.Current_Proof`

## Canonical names and superseded spellings

| `Earlier_Proof` | `Current_Proof` |

## How to add an entry

""" + RULE
        self.write(catalogue.CATALOGUE, text)
        self.assertEqual('', self.check())
        self.write(catalogue.CATALOGUE, text.replace('HttpTests.', 'TenantTests.'))
        self.assertIn('unknown xUnit test method TenantTests.Current_Proof', self.check())
        self.write(catalogue.CATALOGUE, text.replace('- `HttpTests.Current_Proof`', ''))
        self.assertIn('unknown catalogue rule Current_Proof', self.check())

    def test_reference_grammar_includes_every_live_catalogue_heading(self):
        source = (catalogue.ROOT / catalogue.CATALOGUE).read_text()
        identifiers = {name for entry in catalogue.ENTRY.finditer(source)
                       for name in catalogue.IDENTIFIER.findall(entry[1])}
        self.assertTrue(identifiers)
        self.assertEqual(set(), {name for name in identifiers if not catalogue.RULE.fullmatch(f'`{name}`')})

    def test_reverse_check_handles_lowercase_words_and_numeric_suffixes(self):
        for name in ('Descriptors_preserve_array_order', 'Exact_reads_distinguish',
                     'The_registration_marker', 'Problem_Details_Return_500'):
            with self.subTest(name=name):
                self.write('docs/architecture/example.md', f'`{name}` and `ENV_500`')
                errors = self.check()
                self.assertIn('unknown catalogue rule ' + name, errors)
                self.assertNotIn('ENV_500', errors)

    def test_reverse_check_respects_fences_and_reports_file_and_line(self):
        for area in ('decisions', 'standards', 'architecture'):
            path = f'docs/{area}/example.md'
            self.write(path, '~~~\n`Missing_Rule`\n~~~\n`ENV_VAR`\n`Tenant_Is_Present`')
            self.assertEqual('', self.check())
            self.write(path, 'Title\n`Missing_Rule`')
            self.assertIn(f'{path}:2: unknown catalogue rule Missing_Rule', self.check())
            (self.root / path).unlink()

    def test_no_vacuous_success_after_format_changes(self):
        self.write(catalogue.CATALOGUE, '```md\n' + RULE + '```')
        self.assertIn('No Implemented or Partial', self.check())
        self.write(SUITE / 'TenantTests.cs', SOURCE.replace('[Fact]', ''))
        self.assertIn('No backend test declarations', self.check())


if __name__ == '__main__':
    unittest.main()
