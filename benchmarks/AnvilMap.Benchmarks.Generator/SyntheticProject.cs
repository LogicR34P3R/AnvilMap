namespace AnvilMap.Benchmarks.Generator;

public static class SyntheticProject
{
    public const int MappingsPerFile = 3;

    public static string File(int i, string extraMember = "") => $$"""
using System.Collections.Generic;
using AnvilMap;

namespace Perf;

public enum Status{{i}} { A, B, C }

[MapTo(typeof(Order{{i}}Dto))]
public sealed class Order{{i}}
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Total { get; set; }
    public Status{{i}} Status { get; set; }
    public Customer{{i}} Customer { get; set; } = new();
    public List<Line{{i}}> Lines { get; set; } = new();{{extraMember}}
}

public sealed class Order{{i}}Dto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Total { get; set; }
    public string Status { get; set; } = "";
    public Customer{{i}}Dto Customer { get; set; } = new();
    public string CustomerName { get; set; } = "";
    public List<Line{{i}}Dto> Lines { get; set; } = new();
}

[MapTo(typeof(Customer{{i}}Dto))]
public sealed class Customer{{i}} { public int Id { get; set; } public string Name { get; set; } = ""; }
public sealed class Customer{{i}}Dto { public int Id { get; set; } public string Name { get; set; } = ""; }

[MapTo(typeof(Line{{i}}Dto))]
public sealed class Line{{i}} { public int Id { get; set; } public int Quantity { get; set; } public decimal Price { get; set; } }
public sealed class Line{{i}}Dto { public int Id { get; set; } public int Quantity { get; set; } public decimal Price { get; set; } }
""";
}
