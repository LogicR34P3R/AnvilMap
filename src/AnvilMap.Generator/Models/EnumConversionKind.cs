namespace AnvilMap.Generator;

// Which built-in conversion PropertyMappingKind.EnumConversion applies. ToUnderlyingType is a
// numeric cast; ToString projects as a conditional chain over the enum's members (see
// MappingResolver.EnumToStringProjectionTemplate).
internal enum EnumConversionKind
{
    ToUnderlyingType,
    ToString
}
