; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM047 | AnvilMap | Warning | SQL projection not generated because a required property can't be projected
AM048 | AnvilMap | Info | Property excluded from SQL projection because its mapping has no projection
AM049 | AnvilMap | Error | [MapFactory] method can't be used
AM050 | AnvilMap | Info | SQL projection not generated
AM051 | AnvilMap | Error | [MapIncludeWhen] can't be used
