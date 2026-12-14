namespace AnvilMap.Generator;

internal sealed record ProjectionField(string Source, string Destination, string Name)
{
    public string ExpressionType => $"Expression<Func<{Source}, {Destination}>>";
}
