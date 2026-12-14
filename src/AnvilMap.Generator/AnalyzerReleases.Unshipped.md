; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM041 | AnvilMap | Error | MethodName isn't a valid C# identifier
AM042 | AnvilMap | Error | Two mappings from the same source generate the same method name
AM043 | AnvilMap | Warning | ReverseMethodName has no effect without GenerateReverse
AM044 | AnvilMap | Error | [MapInclude] derived mapping wasn't generated

### Removed Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM035 | AnvilMap | Info | Mapping with a context isn't reachable through the generic dispatcher or IMapper
