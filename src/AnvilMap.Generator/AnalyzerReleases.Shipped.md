; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 1.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM001 | AnvilMap | Info | Destination property has no matching source
AM002 | AnvilMap | Info | Projection skipped due to mapping cycle
AM003 | AnvilMap | Error | Incompatible property types
AM004 | AnvilMap | Error | Condition method not found or has an invalid signature
AM005 | AnvilMap | Info | Property excluded from SQL projection due to [MapCondition]
AM006 | AnvilMap | Warning | Destination has no accessible parameterless constructor
AM007 | AnvilMap | Warning | [MapCondition] on an init-only destination property is not supported
AM008 | AnvilMap | Info | Two-argument mapper omitted for init-only destination
AM009 | AnvilMap | Error | Converter method not found or has an invalid signature
AM010 | AnvilMap | Warning | Ambiguous naming-convention flattening match
AM011 | AnvilMap | Warning | Duplicate mapping declaration
AM012 | AnvilMap | Warning | An attribute override targets a property excluded by [MapIgnore]
AM013 | AnvilMap | Error | Required destination property has no resolved mapping
AM014 | AnvilMap | Warning | [MapCondition] on a required destination property is not supported
AM015 | AnvilMap | Warning | [MapIgnore] source type doesn't match any declared mapping
AM016 | AnvilMap | Info | Redundant [MapIgnore] attributes
AM017 | AnvilMap | Warning | Duplicate property-level attribute declaration
AM018 | AnvilMap | Error | Nested or element mapping was itself skipped
AM019 | AnvilMap | Warning | [MapDefault] has no effect here
AM020 | AnvilMap | Warning | [MaxDepth] has no effect here
AM021 | AnvilMap | Warning | [MapProperty] source doesn't exist

## Release 1.1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM022 | AnvilMap | Info | Property excluded from SQL projection due to an enum-to-string conversion
AM023 | AnvilMap | Info | Property excluded from SQL projection due to an unsupported collection shape
AM024 | AnvilMap | Warning | GenerateReverse is not supported on a [MapInclude] mapping
AM025 | AnvilMap | Error | [MapInclude] type isn't derived from the base mapping's source/destination
AM026 | AnvilMap | Error | [MapInclude] derived pair has no mapping of its own
AM027 | AnvilMap | Info | Two-argument mapper omitted for a polymorphic [MapInclude] mapping
AM028 | AnvilMap | Info | SQL projection not generated for a polymorphic [MapInclude] mapping
AM029 | AnvilMap | Warning | Duplicate [MapInclude] for the same derived source type
AM030 | AnvilMap | Warning | [MapUsing] InlineInProjection couldn't inline the converter's body

## Release 2.0.0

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

## Release 3.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM041 | AnvilMap | Error | MethodName isn't a valid C# identifier
AM042 | AnvilMap | Error | Two mappings from the same source generate the same method name
AM043 | AnvilMap | Warning | ReverseMethodName has no effect without GenerateReverse
AM044 | AnvilMap | Error | [MapInclude] derived mapping wasn't generated
AM045 | AnvilMap | Error | Property left out of a strict SQL projection
AM046 | AnvilMap | Error | SQL projection not generated for a strict mapping

### Removed Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM035 | AnvilMap | Info | Mapping with a context isn't reachable through the generic dispatcher or IMapper

## Release 3.1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AM047 | AnvilMap | Warning | SQL projection not generated because a required property can't be projected
AM048 | AnvilMap | Info | Property excluded from SQL projection because its mapping has no projection
AM049 | AnvilMap | Error | [MapFactory] method can't be used
AM050 | AnvilMap | Info | SQL projection not generated
AM051 | AnvilMap | Error | [MapIncludeWhen] can't be used
