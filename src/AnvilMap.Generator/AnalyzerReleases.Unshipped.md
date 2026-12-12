; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM031 | AnvilMap | Error | [MapCollectionKey] can't be applied
AM032 | AnvilMap | Info | Nested property replaced instead of updated in place
AM033 | AnvilMap | Error | A called mapping needs a context this mapping can't supply
AM034 | AnvilMap | Info | Property excluded from SQL projection because its converter takes the mapping context
AM035 | AnvilMap | Info | Mapping with a context isn't reachable through the generic dispatcher or IMapper
AM036 | AnvilMap | Info | [MapDefault] takes precedence over SkipNullSourceValues
AM037 | AnvilMap | Warning | [MapCondition] IncludeInProjection couldn't be applied
AM038 | AnvilMap | Error | Converter or condition method isn't accessible from generated code
AM039 | AnvilMap | Warning | [MapIgnoreProperty] names a property that doesn't exist
AM040 | AnvilMap | Info | Property excluded from SQL projection because its mapping is in a referenced project
