using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AnvilMap.Generator;

// Every [MapTo]/[MapFrom] declaration, keyed by (source, destination) type name. MappingResolver
// needs the full graph since a nested/element type may be mapped by a separate declaration
// elsewhere.
internal sealed class MappingGraph
{
    private readonly Dictionary<(string Source, string Destination), MappingDeclaration> _mappings = new();

    public MappingGraph(ReferencedMappings? referenced = null)
    {
        Referenced = referenced ?? ReferencedMappings.None;
    }

    // Mappings generated in referenced projects; a declaration in this project wins over them.
    public ReferencedMappings Referenced { get; }

    public void Add(MappingDeclaration declaration, Action<Diagnostic>? report = null)
    {
        declaration = ValidateMethodNames(declaration, report);
        Insert(declaration, report);

        if (!declaration.GenerateReverse)
        {
            if (declaration.CustomReverseMethodName is { } ignored)
            {
                report?.Invoke(Diagnostic.Create(
                    Diagnostics.ReverseMethodNameWithoutReverse,
                    LocationOf(declaration),
                    ignored,
                    declaration.Source.DisplayName,
                    declaration.Destination.DisplayName));
            }

            return;
        }

        if (declaration.ExplicitIncludes is { Count: > 0 })
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.GenerateReverseWithMapIncludeUnsupported,
                declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName));
            return;
        }

        // Not routed back through Add() - GenerateReverse itself is never true on a synthesized
        // reverse (see MappingDeclaration.ToReverse), so this can't recurse.
        Insert(declaration.ToReverse(), report);
    }

    // Last-write-wins on a key collision (unchanged behavior), but now surfaced as AM011 -
    // e.g. the same pair declared via both [MapTo] and [MapFrom], two [MapTo]s to the same
    // destination, or a [GenerateReverse]-implied pair colliding with an explicit declaration.
    private void Insert(MappingDeclaration declaration, Action<Diagnostic>? report)
    {
        var key = (declaration.Source.FullyQualifiedName, declaration.Destination.FullyQualifiedName);

        if (_mappings.ContainsKey(key))
        {
            report?.Invoke(Diagnostic.Create(
                Diagnostics.DuplicateMappingDeclaration,
                declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None,
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName));
        }

        _mappings[key] = declaration;
    }

    public void RemoveMethodNameConflicts(Action<Diagnostic>? report)
    {
        var kept = new Dictionary<(string Source, string MethodName), MappingDeclaration>();
        var removed = new List<(string, string)>();

        foreach (var pair in _mappings)
        {
            var declaration = pair.Value;
            var key = (declaration.Source.FullyQualifiedName, declaration.MethodName);

            if (!kept.TryGetValue(key, out var existing))
            {
                kept[key] = declaration;
                continue;
            }

            removed.Add(pair.Key);
            report?.Invoke(Diagnostic.Create(
                Diagnostics.MethodNameConflict,
                LocationOf(declaration),
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName,
                existing.Destination.DisplayName,
                declaration.MethodName));
        }

        foreach (var key in removed)
        {
            _mappings.Remove(key);
        }
    }

    private static MappingDeclaration ValidateMethodNames(MappingDeclaration declaration, Action<Diagnostic>? report)
    {
        if (declaration.CustomMethodName is { } methodName && !IsValidMethodName(methodName))
        {
            declaration = declaration with { CustomMethodName = null };
            report?.Invoke(Diagnostic.Create(
                Diagnostics.InvalidMethodName,
                LocationOf(declaration),
                "MethodName",
                methodName,
                declaration.Source.DisplayName,
                declaration.Destination.DisplayName,
                declaration.MethodName));
        }

        if (declaration.CustomReverseMethodName is { } reverseName && !IsValidMethodName(reverseName))
        {
            declaration = declaration with { CustomReverseMethodName = null };
            report?.Invoke(Diagnostic.Create(
                Diagnostics.InvalidMethodName,
                LocationOf(declaration),
                "ReverseMethodName",
                reverseName,
                declaration.Destination.DisplayName,
                declaration.Source.DisplayName,
                "To" + declaration.Source.SimpleName));
        }

        return declaration;
    }

    private static bool IsValidMethodName(string name)
        => SyntaxFacts.IsValidIdentifier(name) && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None;

    private static Location LocationOf(MappingDeclaration declaration)
        => declaration.MethodHostSymbol.Locations.FirstOrDefault() ?? Location.None;

    public bool TryGetMapping(
        string source,
        string destination,
        out MappingDeclaration declaration)
        => _mappings.TryGetValue((source, destination), out declaration!);

    public bool HasMapping(string source, string destination)
        => _mappings.ContainsKey((source, destination)) || Referenced.TryGet(source, destination, out _);

    // Null when the pair is declared here (or not mapped at all).
    public ReferencedMapping? FindReferenced(string source, string destination)
        => !_mappings.ContainsKey((source, destination)) && Referenced.TryGet(source, destination, out var referenced) ? referenced : null;

    public IReadOnlyCollection<MappingDeclaration> GetMappings()
        => _mappings.Values;
}
