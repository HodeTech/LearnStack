; Internal project analyzer (IsPackable=false). Rules stay unshipped until a package is released.
; See https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------------
LS0001 | Design | Error | Rule "LearnStackException-DomainExceptionThrow" (ADR-0032 § Sub-decision 4 + Amendment 1). DomainException is reserved for programmer errors; expected business-rule violations return Result.Fail(business_rule_violation, ...). Roslyn diagnostic ids must be valid identifiers, so the wire id is LS0001; the hyphenated string is the human-readable rule name.
LS0002 | Security | Error | Rule "LearnStackException-SensitiveExceptionMessage" (ADR-0032 Amendment 6). Bounded sensitive-name checks on directly thrown exception string arguments across production C# projects.
