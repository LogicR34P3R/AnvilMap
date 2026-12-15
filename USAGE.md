# Using AnvilMap

The complete reference: every attribute, every diagnostic, every edge case, task-by-task from
installation through the deep behavioral nuances. [README.md](README.md) is the shorter landing
page — install instructions, a quick-start example, and a feature overview that links back here
for the details.

## Installing

AnvilMap is published on nuget.org: [AnvilMap.Generator](https://www.nuget.org/packages/AnvilMap.Generator).

```
dotnet add package AnvilMap.Generator
```

This one package pulls in `AnvilMap.Abstractions` automatically — you don't need to
reference it separately.

**Requirement: the .NET 10 SDK (or later) to build.** The generator runs inside the C# compiler,
and needs the compiler that ships with the .NET 10 SDK and Visual Studio 2026. An older SDK or IDE
can't load it: the build warns `CS9057` and no mapping code is generated, which then shows up as
errors about missing `To{Dest}()` methods. Check with `dotnet --version`, and pin it in a
`global.json` if your build machines have several SDKs.

This is a build-time requirement only. Your project can target any framework the SDK supports,
such as `net8.0`, `net9.0` or `netstandard2.0`; the generated code adapts to it, and the app runs
on that framework's runtime, without needing .NET 10 installed. The interceptor fast path is the
one feature that also depends on your project's language version: it needs C# 14, the default for
`net10.0` (see [Interceptor-based dispatch](#interceptor-based-dispatch-c-14)).

**As a project reference**, if you're working inside a solution that already contains
AnvilMap's source instead (e.g. you cloned this repo alongside your own project, or want to
track an unreleased change):

```xml
<ItemGroup>
  <ProjectReference Include="..\AnvilMap\src\AnvilMap.Abstractions\AnvilMap.Abstractions.csproj" />
  <ProjectReference Include="..\AnvilMap\src\AnvilMap.Generator\AnvilMap.Generator.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false" />
</ItemGroup>
```

## Quick start

Declare a mapping by putting `[MapTo]` on your source type — the entity, not the DTO:

```csharp
using AnvilMap;

[MapTo(typeof(UserDto))]
public sealed class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class UserDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}
```

That's it — no separate mapping profile, no fluent configuration. Build the project, and you can
call:

```csharp
var user = new User { Id = 1, Name = "Ada" };
UserDto dto = user.ToUserDto();
```

Properties are matched by exact name by default. Anything you need to customize (renames,
conditions, computed values, nested objects) is declared with more attributes right there on
`User` — see "Customizing a mapping" below.

If your entities live in a core/domain layer that shouldn't reference the DTOs/view models built
from them, put the declaration on the DTO instead, with `[MapFrom]` in place of `[MapTo]` — it's
the same mapping, just declared from the other side:

```csharp
using AnvilMap;

// User has no reference to UserDto anywhere.
public sealed class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

[MapFrom(typeof(User))]
public sealed class UserDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}
```

Generates the exact same `user.ToUserDto()`. See "Customizing a mapping" below for how the
attributes behave when placed on the DTO this way instead of on the source.

## What gets generated

For every `[MapTo(typeof(Dest))]` declaration, the generator emits into one file for the whole
project, regenerated on every build. The mapping methods go on a public static class named after
the project's assembly, `AnvilMap.GeneratedMappings_{Assembly}` (for example
`GeneratedMappings_MyApp_Domain`). You never need its name, since they're extension methods. The
dispatcher and the DI service are `internal`, so every project gets its own without them
colliding:

| What | Signature | Use it for |
|---|---|---|
| Imperative mapper | `Dest To{Dest}(this Source source)` | The common case — map one object to a new instance. |
| Imperative mapper (populate) | `Dest To{Dest}(this Source source, Dest destination)` | Map into an object you already have (e.g. an EF Core entity you're updating). Omitted if `Dest` has `init`-only properties — see "Init-only and record destinations" below. |
| Projection expression | `Expression<Func<Source, Dest>> {Source}To{Dest}Projection` | A real expression tree, built only from object initializers — no method calls — so it's translatable by any LINQ provider, including EF Core. Qualified by both the source and destination name, since a destination can have more than one source (multiple `[MapFrom]`). |
| Projection extension | `IQueryable<Dest> ProjectTo{Dest}(this IQueryable<Source> source)` | `dbContext.Users.ProjectToUserDto()` — applies the expression above to a query. Only the columns you actually mapped are selected; nothing else comes back from the database. |
| Generic projection (`GeneratedMappings`, internal) | `IQueryable<TDest> ProjectedTo<TDest>(this IQueryable source)` | `query.ProjectedTo<UserDto>()` — the same projection, picked by the query's element type and `TDest`, for generic code that only knows the view model type. Also on `IMapper`. |
| Generic dispatcher (`GeneratedMappings`, internal) | `TDest Map<TDest>(object source)` / `Map<TSource,TDest>(TSource source)` / `Map<TSource,TDest>(TSource source, TDest destination)` | Type-erased mapping by runtime type, backed by a `FrozenDictionary` lookup — not a chain of `if`/`is` checks. Useful for generic infrastructure code that doesn't know the concrete types at compile time. On C# 14, a call to the two-type-argument overloads written directly (not through `IMapper`) with both types statically known gets an automatic, faster path — see "Interceptor-based dispatch" below. |
| DI service (internal) | `AnvilMapService : IMapper` | Wraps the dispatcher above behind an injectable interface. |
| DI registration | `IServiceCollection AddAnvilMap(this IServiceCollection services)` | Registers `AnvilMapService` as the singleton `IMapper`. Only emitted when the project references `Microsoft.Extensions.DependencyInjection.Abstractions`. |

Every one of these is produced by a Roslyn incremental source generator at build time — nothing
runs at your app's startup to build a configuration, and there's no reflection at runtime. The
generated file is ordinary C#; you can open it (see "Inspecting the generated code" below), set
a breakpoint in it, and step through it like any other method.

## Using it in your code

**Imperative, in-memory:**

```csharp
UserDto dto = user.ToUserDto();
```

**Via dependency injection**, when the calling code shouldn't know about the generated types
directly:

```csharp
// Startup/composition root (or services.AddSingleton<IMapper, AnvilMapService>() without
// Microsoft.Extensions.DependencyInjection)
services.AddAnvilMap();

// Wherever you need it
public sealed class UserService(IMapper mapper)
{
    public UserDto GetUserDto(User user) => mapper.Map<User, UserDto>(user);
}
```

`IMapper.Map<TDestination>(object source)` is also available when you only know the source's
*runtime* type (e.g. in a generic repository) — it resolves the right mapping by looking up
`source.GetType()`, and throws `InvalidOperationException` if no `[MapTo]` declaration produced
a mapping for that pair.

**SQL projection with EF Core:**

```csharp
List<UserDto> dtos = await dbContext.Users
    .Where(u => u.IsActive)
    .ProjectToUserDto()
    .ToListAsync();
```

Compose it with the rest of your LINQ query exactly like `.Select()` — because that's literally
what it does under the hood (`source.Select(UserToUserDtoProjection)`). Only the properties present
on `UserDto` are ever selected from the database.

**Generic SQL projection**, for code that only knows the view model type, such as a generic CQRS
query handler:

```csharp
public sealed class ListQueryHandler<TEntity, TViewModel>(AppDbContext db, IMapper mapper)
    where TEntity : class
{
    public Task<List<TViewModel>> Handle(CancellationToken ct)
        => db.Set<TEntity>().ProjectedTo<TViewModel>().ToListAsync(ct);   // or mapper.ProjectedTo<TViewModel>(db.Set<TEntity>())
}
```

`ProjectedTo<TDestination>()` looks up the generated projection by the query's element type
(`IQueryable.ElementType`) and `TDestination`, then applies it with `Select`. The expression is
identical to the one `ProjectTo{Dest}()` uses, so the SQL is the same. The lookup is a dictionary
built from the generated projections the first time it's used, with no reflection or runtime code generation,
so it's AOT-safe. It covers this project's mappings and those of every project it references.

- The element type has to be the mapping's source type exactly. A query over a derived type finds
  the derived type's own mapping, not the base type's.
- It throws `InvalidOperationException` when no projection exists for the pair: either no mapping
  is declared, or its projection wasn't generated (`AM002` for a cycle, `AM028` for polymorphism).
  The typed `ProjectTo{Dest}()` catches that at compile time instead, so prefer it wherever the
  types are known.
- The name differs from AutoMapper's `ProjectTo<T>()` on purpose, so both can be used side by side
  while you migrate.

## Customizing a mapping

All of these normally go on the **source** type, next to `[MapTo]`. If your mapping is declared
the other way round, with `[MapFrom]` on the destination (see Quick start above), every one of
`[MapProperty]`, `[MapCondition]`, `[MapUsing]`, `[MapDefault]`, and `[MapInclude]` can be placed
there instead — the `Type` argument that normally names the destination now names the source
instead (matching `[MapFrom]`'s own argument), and everything else, including the property-name
arguments, keeps its usual meaning:

```csharp
[MapFrom(typeof(User))]
[MapUsing(typeof(User), nameof(FullName), nameof(ComputeFullName))]
public sealed class UserDto
{
    public string FullName { get; set; } = "";

    // Lives here, not on User - it's fine for the DTO to reference User.FirstName/LastName.
    public static string ComputeFullName(User source) => $"{source.FirstName} {source.LastName}";
}
```

The one real difference: a `[MapCondition]`/`[MapUsing]` method is looked up on whichever type
physically carries the attribute, so for a `[MapFrom]`-declared mapping it's expected on the
destination (the DTO), not the source — which is the point, since the source still isn't allowed
to know about the destination.

**Rename a property** (`[MapProperty]`):

```csharp
[MapTo(typeof(UserDto))]
[MapProperty(typeof(UserDto), nameof(Email), nameof(UserDto.EmailAddress))]
public sealed class User
{
    public string Email { get; set; } = "";
}
```

The source name can also be a dotted path into a nested property (e.g. `"HomeAddress.City"`),
letting you pick a specific nested source explicitly instead of relying on
[naming-convention flattening](#naming-convention-flattening) to guess it.

**Exclude a destination property** from being reported as unmapped (`[MapIgnore]`, put on the
*destination* property itself — the one exception to "config lives on the source"):

```csharp
public sealed class UserDto
{
    [MapIgnore]
    public int ComputedOnly { get; set; }
}
```

With no argument, this excludes the property from every mapping into `UserDto`, regardless of
source. Pass a source type to scope the exclusion to just that mapping instead — useful when the
same destination has more than one source (multiple `[MapFrom]`) and the property should still
be mapped normally from the others:

```csharp
[MapFrom(typeof(LegacyUser))]
[MapFrom(typeof(User))]
public sealed class UserDto
{
    // Left unmapped only when built from LegacyUser; still mapped from User.
    [MapIgnore(typeof(LegacyUser))]
    public string Email { get; set; } = "";
}
```

`[MapIgnore]` is repeatable, so a property can be ignored for several specific sources by
decorating it with one attribute per source type. It always wins over anything else configured
for that property in the excluded mapping — a `[MapCondition]`, `[MapUsing]`, `[MapDefault]`, or
`[MapProperty]` on an ignored property is dead code and reported as AM012.

Two more checks catch likely mistakes: a `[MapIgnore(typeof(X))]` where `X` never actually maps
into that destination — a typo, or stale after a rename — is reported as AM015 rather than
silently doing nothing; and an unscoped `[MapIgnore]` alongside a scoped one, or the same source
type named twice, is reported as AM016 (a tidiness nag, not a bug).

When the destination type can't carry attributes, `[MapIgnoreProperty(typeof(UserDto),
nameof(UserDto.ComputedOnly))]` on the declaring type does the same for that one mapping (see
[Configuration classes](#configuration-classes)).

**Gate a property on a runtime condition** (`[MapCondition]`) — a `static bool` method on the
source type decides whether the property gets assigned:

```csharp
[MapTo(typeof(PostDto))]
[MapCondition(typeof(PostDto), nameof(PostDto.Body), nameof(ShouldMapBody))]
public sealed class Post
{
    public string Body { get; set; } = "";
    public bool IsDraft { get; set; }

    public static bool ShouldMapBody(Post source) => !source.IsDraft;
}
```

The condition method can optionally also accept the destination (`static bool
Method(TSource, TDestination?)`), e.g. to only overwrite a value that isn't already set. Honored
by the imperative mapper and `IMapper`. By default a conditioned property is left out of
`.ProjectTo{Dest}()` entirely (`AM005`), since a method call can't be translated to SQL.

Set `IncludeInProjection = true` to keep it in the projection instead. The condition's body is
inlined, so the projection reads `(condition) ? value : fallback`, which translates to a SQL
`CASE`:

```csharp
[MapCondition(typeof(PostDto), nameof(PostDto.Body), nameof(ShouldMapBody), IncludeInProjection = true)]
// projects as: Body = (!(source).IsDraft) ? source.Body : default(string)
```

- Only the `bool Method(TSource)` form with a single-expression body can be inlined, under the
  same rules as `InlineInProjection` below. A condition that takes the destination or the mapping
  context, or that can't be inlined, reports `AM037` and is left out as before (`AM005`).
- The fallback when the condition is false is the property's `[MapDefault]` value if it has one,
  otherwise `default`. In-memory mapping instead leaves the destination's own value alone, so a
  property with an initializer (`= "";`) maps to `""` but projects to `null` unless you give it a
  matching `[MapDefault]`.

**Enum conversions are automatic** — no `[MapUsing]` needed for an `enum` source property
mapped to its own underlying integral type (`Status` → `int`, via a cast) or to `string` (via
`.ToString()`). Any other mismatch (a different numeric type, `string` back to an `enum`, a
narrowing conversion) still requires an explicit `[MapUsing]` or is reported as `AM003` — this
generator never guesses at a lossy conversion. Both are in `.ProjectTo{Dest}()` too. The cast is
a plain cast; `.ToString()` can't be translated to SQL, so the projection compares the value with
each member instead:

```csharp
State = (source.State == Status.Active ? "Active" : source.State == Status.Inactive ? "Inactive" : ((int)source.State).ToString())
```

EF Core turns that into a SQL `CASE`, and it gives the same text as `.ToString()`, including the
number for a value that isn't a named member. Two kinds of enum can't be reproduced this way and
are left out of the projection (`AM022`), though the in-memory mapper still uses `.ToString()`: a
`[Flags]` enum, where a combined value reads `"Read, Write"`, and an enum with two members that
share a value.

Ordinary implicit C# conversions (`int` widening to `long`, `DateTime` to `DateTimeOffset`, and so
on) already work without any of this — they're plain C# assignments, not something this generator
needs to handle specially. An explicit `[MapUsing]` on the same property always overrides the
automatic conversion — e.g. to map an enum to a specific string label instead of its member name,
or to project a `[Flags]` enum some other way, since a `[MapUsing]` converter is inlined into the
projection as-is (translatability is still your responsibility, same as any other `[MapUsing]`).

**Compute a value from a custom method** (`[MapUsing]`) — for a destination property that
doesn't correspond to any single source property:

```csharp
[MapTo(typeof(UserDto))]
[MapUsing(typeof(UserDto), nameof(UserDto.FullName), nameof(ComputeFullName))]
public sealed class User
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";

    public static string ComputeFullName(User source) => $"{source.FirstName} {source.LastName}";
}
```

Unlike `[MapCondition]`, this *is* honored in SQL projections — by default as a method call
(`Entity.ComputeFullName(source)`), so it's your responsibility to keep the method translatable
by your LINQ provider (simple expressions like string interpolation over other mapped properties
are fine; anything the provider can't translate will fail at query-execution time, the same as
writing `.Select()` by hand).

**`InlineInProjection` splices the converter's own body into the projection instead of calling
it**, so the query provider's translator can see into the logic directly instead of hitting an
opaque call it may or may not recognize:

```csharp
[MapUsing(typeof(UserDto), nameof(UserDto.FullName), nameof(ComputeFullName), InlineInProjection = true)]
```

Only eligible when `ComputeFullName`'s body is a single expression — an expression-bodied member
(`=> ...;`), or a block with exactly one `return` statement. Anything else (locals, branching,
loops, multiple statements) — along with a handful of narrower cases this generator isn't
confident it can rewrite correctly (a `nameof(...)` inside the body, a reference to a generic
type/method, or a reference to a `private`/`protected` member that wouldn't be reachable from the
generated file) — falls back to the ordinary method-call emission, with an `AM030` diagnostic
explaining why. False by default: silently changing an existing converter's projection behavior
could be surprising (e.g. one intentionally relying on the opaque-call shape for an EF Core
`[DbFunction]`-mapped method). Note that inlining only removes *this* opacity layer — a spliced
expression that itself needs `.ToImmutableArray()`/`new ObservableCollection<T>(...)` internally
is no more translatable inlined than it was as a call, so this doesn't rescue `AM022`/`AM023`'s
own excluded cases.

**`ProjectUsing` gives the projection its own method** when the converter's logic can't be
translated by the query provider (a dictionary lookup, a regex, a converter taking the mapping
context):

```csharp
[MapTo(typeof(OrderDto))]
[MapUsing(typeof(OrderDto), nameof(OrderDto.Label), nameof(ToLabel), ProjectUsing = nameof(ToLabelSql))]
public sealed class Order
{
    public Status Status { get; set; }

    public static string ToLabel(Order source) => Labels[source.Status];
    public static string ToLabelSql(Order source)
        => source.Status == Status.Active ? "On" : source.Status == Status.Closed ? "Off" : "?";
}
```

`ToOrderDto()` calls `ToLabel`; `ProjectToOrderDto()` calls `ToLabelSql`, which translates to a
SQL `CASE`. The projection method takes `(TSource)` only, never the context, and is looked up like
the converter (a wrong signature is `AM009`). With `InlineInProjection = true`, it's the projection
method that's inlined. A context-taking converter with a `ProjectUsing` stays in the projection
instead of being left out (`AM034`). Keeping the two methods consistent is up to you.

**Substitute a default when the value would be null** (`[MapDefault]`):

```csharp
[MapTo(typeof(UserDto))]
[MapDefault(typeof(UserDto), nameof(UserDto.DisplayName), "Unknown")]
public sealed class User
{
    public string? DisplayName { get; set; }
}
```

Emits `source.DisplayName ?? "Unknown"` (translated as SQL `COALESCE` in projections). Only
takes effect on a directly-matched or `[MapUsing]`-converted property whose type can actually be
`null` (a reference type or `Nullable<T>`) — silently has no effect otherwise.

**Nothing needed for a nested/renamed property that matches a naming convention** — if
`HomeAddressCity` on the destination has no direct match, the generator automatically tries
`source.HomeAddress.City`:

```csharp
[MapTo(typeof(UserDto))]
public sealed class User
{
    public Address HomeAddress { get; set; } = new();
}

public sealed class Address
{
    public string City { get; set; } = "";
}

public sealed class UserDto
{
    public string HomeAddressCity { get; set; } = ""; // <- source.HomeAddress.City automatically
}
```

This only fires when there's no explicit `[MapProperty]` override and the match is unambiguous —
see the Diagnostics table below for what happens when it isn't.

## Configuration classes

`[MapTo]` and `[MapFrom]` both need one of the two mapped types to carry the declaration. When
neither should (they live in projects that mustn't reference each other, they're generated, or
you'd rather keep a feature's mappings together), declare the mapping on a separate class with
`[MapBetween(typeof(Source), typeof(Destination))]`:

```csharp
[MapBetween(typeof(Board), typeof(BoardDto))]
[MapProperty(typeof(BoardDto), nameof(Board.Name), nameof(BoardDto.Label))]
[MapUsing(typeof(BoardDto), nameof(BoardDto.Owner), nameof(ResolveOwner))]
[MapIgnoreProperty(typeof(BoardDto), nameof(BoardDto.AuditTrail))]
internal static class BoardMap
{
    internal static string ResolveOwner(Board source) => $"owner-{source.OwnerId}";
}
```

This generates exactly what `[MapTo(typeof(BoardDto))]` on `Board` would:
`board.ToBoardDto()`, `ProjectToBoardDto()`, and the dispatcher and `IMapper` entries,
all generated in the same place as for `[MapTo]`. Call sites don't depend on where a mapping was
declared.

- **One mapping pair per class.** Every companion attribute (`[MapProperty]`, `[MapUsing]`,
  `[MapCondition]`, `[MapDefault]`, `[MapInclude]`, `[MapCollectionKey]`) names the destination
  type as its first argument, as it would next to `[MapTo]`. `GenerateReverse`, `MaxDepth`,
  `UpdateNestedInPlace`, `SkipNullSourceValues` and `Context` work as on `[MapTo]`.
- **Group by feature with nesting.** Put several pair classes inside an ordinary static class;
  the generator finds nested ones the same as top-level ones:

  ```csharp
  public static class BoardMappings
  {
      [MapBetween(typeof(Address), typeof(AddressDto))]
      internal static class AddressMap { }

      [MapBetween(typeof(Board), typeof(BoardDto))]
      internal static class BoardMap { /* converters */ }
  }
  ```

- **Converter and condition methods are looked up on the configuration class**, and the
  generated code calls them from its own class, so they (and every class containing them)
  must be `internal` or `public`. A `private` one is reported as `AM038` and the property is
  skipped. The same rule applies to methods on a `[MapTo]`/`[MapFrom]` type.
- **`[MapIgnoreProperty(typeof(Dest), nameof(Dest.Prop))]`** replaces `[MapIgnore]`, which has
  to sit on the destination property itself. It also works next to `[MapTo]`/`[MapFrom]`. A name
  the destination doesn't have is reported as `AM039`, and the same name twice as `AM017`.
- Declaring the same pair with `[MapBetween]` and with `[MapTo]`/`[MapFrom]` is a duplicate
  declaration (`AM011`), as for any other two declarations of one pair.

## Nested objects and collections

If both `User` and `Address` have their own `[MapTo]` declarations, a `User.HomeAddress` property
mapping to `UserDto.HomeAddress` is wired up automatically — no attribute needed, as long as both
types are mapped *somewhere in the same project*. The same applies to collections
(`List<T>`/arrays/`IEnumerable<T>`): if the element types have a mapping between them, the
collection property maps automatically, materialized into whatever collection shape the
destination declares (`List<T>`, `T[]`, `HashSet<T>`/`ISet<T>`, `ImmutableArray<T>`,
`ObservableCollection<T>`). `ImmutableArray<T>`/`ObservableCollection<T>` are imperative-only —
excluded from `.ProjectTo{Dest}()` with `AM023`, since they aren't confirmed translatable by SQL
query providers the way `List<T>`/`T[]`/`HashSet<T>` are. A destination collection shape this
generator doesn't recognize (and that `List<T>` doesn't already implicitly convert to) reports
`AM003` instead of emitting code that wouldn't compile. Note that a `[MapUsing]` override doesn't
rescue this the way it does for `AM022` (below) — not even with `InlineInProjection` (above):
wrapping `.ToImmutableArray()`/`new ObservableCollection<T>(...)` in your own converter doesn't
make it any more translatable than the automatic version, whether it's called as a method or
spliced inline.

## Updating collections by key

By default, the two-argument `To{Dest}(source, destination)` overload *replaces* a collection
property with a newly mapped one. For an EF Core tracked entity that's usually wrong: the tracked
child entities are thrown away and new, untracked ones take their place. `[MapCollectionKey]`
makes the overload update the existing collection instead, matching items by key:

```csharp
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Rules), nameof(RuleDto.Id), nameof(Rule.Id))]
public sealed class BoardDto
{
    public List<RuleDto> Rules { get; set; } = new();
}

var entity = await db.Boards.Include(d => d.Rules).SingleAsync(d => d.Id == id);
dto.ToBoard(entity);
await db.SaveChangesAsync();
```

For each source item:
- an existing destination item with the same key is mapped onto in place, through the element
  mapping's own two-argument overload, so it keeps its identity;
- otherwise a new item is mapped and added.

Existing destination items whose key has no matching source item are removed. Set
`OnUnmatched = UnmatchedItemBehavior.Keep` to leave them alone instead (add-or-update, never
delete). Whether EF Core then deletes a removed child depends on your relationship configuration.

Other details:
- A `null` source collection leaves the destination collection untouched by default. Set
  `OnNullSource = NullSourceBehavior.TreatAsEmpty` to treat it as an empty collection instead:
  every existing item is then unmatched, so it's removed one by one (or kept, with
  `OnUnmatched = UnmatchedItemBehavior.Keep`), and the collection object itself stays in place.
  This takes precedence over `SkipNullSourceValues` for that property.
- A `null` destination collection is replaced with a newly mapped one (it stays `null` when the
  source is `null` too).
- With a key type that can be `null`, destination items with a `null` key are left alone and
  source items with a `null` key are always added.
- Two destination items with the same key throw `InvalidOperationException` by default, rather
  than one of them being silently dropped. Set `DuplicateKeys = DuplicateKeyBehavior.MatchInOrder`
  when duplicates are expected (e.g. several new items with `Id` 0): each source item then takes
  the first remaining destination item with its key, each destination item is matched at most
  once, and duplicate source keys are fine too. It has the same result as an equivalent
  `MatchUsing`, at the cost of a dictionary lookup.
- Matched items keep their position in the destination collection, and new items are appended
  in source order. The destination isn't reordered to follow the source.
- A `null` item in the source collection throws `NullReferenceException`.
- The source key's type must be implicitly convertible to the destination key's type.
- The element pair needs its own mapping with a two-argument overload, and so does the mapping
  carrying the attribute. The destination collection's type must support `Add` and `Remove`
  (`List<T>`, `ICollection<T>`, `HashSet<T>`, `ObservableCollection<T>`; not arrays,
  `IEnumerable<T>` or `ImmutableArray<T>`), and the property must have a setter. Anything that
  doesn't fit is reported as `AM031`.
- Keyed collections nest to any depth. Each matched item is updated through its own two-argument
  overload, so its own keyed collections are updated in place too, and a `[MapCondition]` that
  takes the destination receives that matched item. The mapping context is passed down unchanged;
  per-item state comes from the matched item, not from a separate context per item.
- Projections are unaffected: `.ProjectTo{Dest}()` always builds new instances.
- Not carried over to a `GenerateReverse` mapping. Declare a separate `[MapCollectionKey]` on the
  destination type if the reverse direction needs one.

### Composite keys

When an item is identified by more than one property, pass arrays of key properties. An item
matches when every source key equals the destination key at the same position:

```csharp
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Entries),
    new[] { nameof(EntryDto.TenantId), nameof(EntryDto.Code) },
    new[] { nameof(Entry.TenantId), nameof(Entry.Code) })]
public sealed class BoardDto { /* ... */ }
```

This is the attribute version of an AutoMapper
`EqualityComparison((s, d) => s.TenantId == d.TenantId && s.Code == d.Code)`. The parts are
combined into a tuple and looked up in a dictionary, exactly like a single key. Each source key's
type must be implicitly convertible to its destination key's type. If any part of a key is `null`,
the item never matches: destination items like that are left alone and source items like that are
always added. Both arrays must have the same length, otherwise it's reported as `AM031`.

### Matching with a method (`MatchUsing`)

When "the same item" isn't plain equality, name a `static bool` method instead of keys:

```csharp
[MapTo(typeof(Board))]
[MapCollectionKey(typeof(Board), nameof(Board.Entries), MatchUsing = nameof(IsSameEntry))]
public sealed class BoardDto
{
    public List<EntryDto> Entries { get; set; } = new();

    internal static bool IsSameEntry(EntryDto source, Entry existing)
        => string.Equals(source.Code, existing.Code, StringComparison.OrdinalIgnoreCase);
}
```

- The signature is `bool Method(TSourceElement source, TDestinationElement existing)`. A mapping
  with a `Context` can also take the context as a third parameter.
- The method is declared on the type carrying the attribute (the configuration class for
  `[MapBetween]`) and must be `internal` or `public` (`AM038`).
- Each source item takes the **first** remaining destination item the method accepts, and each
  destination item is matched at most once. A second source item that would match the same
  destination item is added as a new item instead.
- Unmatched items, `OnUnmatched`, and `null` collections behave the same as with keys.
- It can't be combined with key properties in the same attribute (`AM031`).

### Rebuilding in source order (`Rebuild`, `ParentProperty`, `OrderProperty`)

By default matched items stay where they are and new items are appended. Set `Rebuild = true` to
clear the collection and re-add the items in source order instead (unmatched items kept by
`OnUnmatched = Keep`, and items with a `null` key, go after them). `ParentProperty` names a
property on the element that's set to the object owning the collection, and `OrderProperty` an
`int` property set to the item's 0-based position; either one implies `Rebuild`.

### Moving items between collections (`Pool`)

In a tree (branches holding items, items holding branches), an item can move to another branch.
Matching against the new branch's own items can't find it. A `MatchPool<TKey, TItem>` holds every
existing item of the tree, indexed by key, and every collection that names it takes its items
from there:

```csharp
public sealed class TreeContext
{
    public MatchPool<int, Item> Items { get; } = new();
}

[MapBetween(typeof(ContainerModel), typeof(Container), Context = typeof(TreeContext))]
[MapCollectionKey(typeof(Container), nameof(Container.Items), nameof(IItemModel.Id), nameof(Item.Id),
    Pool = nameof(TreeContext.Items),
    ParentProperty = nameof(Item.Parent),
    OrderProperty = nameof(Item.Position))]
public static class ContainerMap { }

var context = new TreeContext();
foreach (var item in AllItems(root))   // walk the loaded tree once
{
    context.Items.Add(item.Id, item);
}

model.ToContainer(root, context);
await db.SaveChangesAsync();
```

For each source item:
- a new item (key equal to the key type's default, e.g. `0`, or whatever `IsNew` says) is mapped
  and added;
- otherwise the existing item with that key is taken from the pool and updated in place, wherever
  it was before (through the element's two-argument overload, so polymorphic updates and
  `OnTypeMismatch` work as usual);
- a key that isn't in the pool (or was already taken) throws `InvalidOperationException`.

Each collection is then rebuilt in source order with parent and position set. An item that moved
disappears from its old collection because that collection is rebuilt too. Items nobody took are
left in `pool.Remaining`; with EF Core and a required relationship they're deleted as orphans on
`SaveChanges`.

- `Pool` names a property or field of the mapping's `Context` type. Its key type must be the
  destination key's type and its item type the collection's element type. It needs a single key
  property, can't be combined with `MatchUsing`, and ignores `OnUnmatched`.
- `IsNew = nameof(Method)` names a `static bool Method(TSourceElement)` (optionally with the
  context) on the type carrying the attribute.
- Nested collections (e.g. a folder's own content, mapped with `UpdateNestedInPlace`) receive the
  same context, so the same pool reaches every level.
- Filling the pool is up to you: the generator can't know how to walk your tree.

### Which one to use

| Use | When | Cost |
|---|---|---|
| Single key | Items have one identifying property (`Id`). | Dictionary lookup: grows linearly with the collection size. |
| Composite key | Items are identified by several properties that must all be equal (`TenantId` + `Code`), i.e. an `EqualityComparison` made only of `==` joined by `&&`. | Same as a single key. |
| `MatchUsing` | Anything else: case-insensitive or normalized comparisons, ranges or tolerances, "this property *or* that one" (`Id`, or `ExternalRef` while `Id` is still 0), or a match that needs the mapping context. | Every source item is compared with every remaining destination item, so time grows with *source × destination* count. Fine for tens or a few hundred items. For large collections, prefer a key. |

Start with a key whenever the comparison is plain equality, even across several properties. Keys
are faster, and they detect two destination items with the same key (`InvalidOperationException`,
unless `DuplicateKeys = MatchInOrder`), which `MatchUsing` can't do.

## Updating nested objects in place

The two-argument overload also replaces nested objects by default
(`destination.Owner = source.Owner.ToOwner()`), which has the same problem for tracked entities.
Opt in per mapping with `UpdateNestedInPlace`:

```csharp
[MapTo(typeof(Board), UpdateNestedInPlace = true)]
public sealed class BoardDto
{
    public OwnerDto Owner { get; set; } = new();
}
```

Each nested object is then mapped onto the destination's existing instance through the nested
mapping's own two-argument overload, so it keeps its identity and any state the mapping doesn't
touch (e.g. its database key):
- If the destination's instance is `null`, a new one is mapped and assigned.
- If the source's is `null`, the destination's is set to `null`.

The option applies to the two-argument overload of the mapping that declares it. Nested mappings
need their own `UpdateNestedInPlace` to go deeper. It combines with `[MapCollectionKey]`: keyed
items are mapped onto through the element mapping's two-argument overload, which honors that
mapping's own `UpdateNestedInPlace`.

A nested property is still replaced, with an `AM032` info diagnostic explaining why, when its
destination is a value type or the nested mapping has no two-argument overload. That happens when
its destination has `init`-only properties, is built through a constructor, or is a polymorphic
`[MapInclude]` mapping. Like `MaxDepth`, the option carries over to a `GenerateReverse` mapping.

## Skipping null source values (partial updates)

A patch DTO usually carries only the fields the client changed and leaves the rest `null`. Set
`SkipNullSourceValues` so those nulls leave the destination alone instead of overwriting it:

```csharp
[MapTo(typeof(Customer), SkipNullSourceValues = true)]
public sealed class CustomerPatch
{
    public string? Name { get; set; }
    public int? Age { get; set; }
    public AddressDto? Address { get; set; }
}

patch.ToCustomer(existingCustomer); // only the non-null fields change
```

Every source property that can hold `null` gets a null check before it's assigned. That means
reference types and `Nullable<T>`, whatever their nullable annotation, because deserialized DTOs
often hold `null` in non-annotated properties too. Non-nullable value types are always assigned.
- A flattened path (`source.Owner.Name`) is skipped when any reference-type segment is null.
- A `[MapUsing]` converter that returns a reference or `Nullable<T>` type is called, and its
  result is only assigned when it isn't `null`.
- A `[MapCondition]` is only evaluated for a non-null value.
- With `UpdateNestedInPlace`, a null nested source leaves the destination's nested object as it
  is instead of setting it to `null`. A null keyed collection (`[MapCollectionKey]`) is left as
  it is too, so its items aren't removed.
- A property with a `[MapDefault]` keeps substituting its default for `null` (`AM036`).

The one-argument `To{Dest}(source)` overload maps onto a new instance through the same code, so
a null source value there keeps whatever the destination's constructor or initializer set.
Constructor arguments and `init`-only properties are always passed, and `ProjectTo{Dest}` is
unaffected. Like `MaxDepth`, the option carries over to a `GenerateReverse` mapping.

## Passing a mapping context

Converters are static, but some need runtime state: a lookup table, a tenant, or a service.
Declare a context type on the mapping and pass the value in when you map:

```csharp
public sealed class BoardContext(IOwnerLookup owners)
{
    public IOwnerLookup Owners { get; } = owners;
}

[MapTo(typeof(Board), Context = typeof(BoardContext))]
[MapUsing(typeof(Board), nameof(Board.Owner), nameof(ResolveOwner))]
[MapCondition(typeof(Board), nameof(Board.Name), nameof(CanRename))]
public sealed class BoardDto
{
    public int OwnerId { get; set; }
    public string Name { get; set; } = "";

    public static Owner ResolveOwner(BoardDto source, BoardContext context)
        => context.Owners.Find(source.OwnerId);

    public static bool CanRename(BoardDto source, Board? destination, BoardContext context)
        => context.Owners.CanRename(destination);
}

var entity = dto.ToBoard(new BoardContext(owners));
dto.ToBoard(existingEntity, context);
```

The generated methods take the context as their last parameter, `To{Dest}(source, context)` and
`To{Dest}(source, destination, context)`, in place of the overloads without it, so the context
can't be forgotten. Your code (or a DI-registered factory) creates the context, so it can hold
anything a constructor can receive.

With a context declared:
- A `[MapUsing]` converter may take `(TSource, TContext)` as well as `(TSource)`.
- A `[MapCondition]` method may take `(TSource, TDestination?, TContext)` or
  `(TSource, TContext)` as well as the usual shapes. The signature with the most parameters wins.
- The context's parameter type may be the declared type or anything it implicitly converts to
  (e.g. a base class or interface).

The context flows on through nested objects, collection elements, keyed collection updates,
`UpdateNestedInPlace`, `MaxDepth` recursion and `[MapInclude]` derived mappings, whenever the
called mapping declares a context of its own. That context must be the same type as the caller's,
or one the caller's implicitly converts to. A mapping without a context can't call one that has a
context: that's error `AM033`. A called mapping without a context is used as usual.

`IMapper` and the generic `GeneratedMappings.Map` take a context too:

```csharp
var view = mapper.Map<IItemView>(item, viewContext);
mapper.Map(model, existingEntity, viewContext);
```

The context goes to the mapping for the source's runtime type, and on from there. A mapping
without a `Context` ignores it, so you can pass one regardless. A context of the wrong type throws
`InvalidOperationException`, and so does calling a context mapping through an overload without
one. Interceptors only cover the overloads without a context.

`ProjectTo{Dest}` has no context to give, so it leaves out a property whose converter takes the context (`AM034`). A
constructor argument gets its type's default instead. Give the converter a context-free
`ProjectUsing` method to keep the property in the projection. Other properties project as usual.

`Context` carries over to a `GenerateReverse` mapping.

## Naming-convention flattening

When a destination property has no exact-name match and no explicit `[MapProperty]` override,
the generator tries splitting its name at PascalCase boundaries against a chain of nested source
properties:

```csharp
[MapTo(typeof(UserDto))]
public sealed class User
{
    public Address HomeAddress { get; set; } = new();
}

public sealed class Address
{
    public string City { get; set; } = "";
}

public sealed class UserDto
{
    public string HomeAddressCity { get; set; } = "";
}
```

`UserDto.HomeAddressCity` has no exact match on `User`, so the generator tries `Home.AddressCity`
(no `Home` property exists) and `HomeAddress.City` (matches) — producing
`destination.HomeAddressCity = source.HomeAddress.City;`. This is a fallback for the default
name-matching path only — it never runs when an explicit `[MapProperty]` override is present for
that destination property (see below for how to name a nested path explicitly instead).

A nullable reference along the way (`Address? HomeAddress`) is checked for null first. When it is
null, the destination gets the property's `[MapDefault]` value, or `default` without one:

```csharp
destination.HomeAddressCity = (source.HomeAddress == null ? default(string)! : source.HomeAddress.City);
```

The projection uses the same conditional, which EF Core translates; with a `LEFT JOIN` it usually
reduces to the plain column. Under `SkipNullSourceValues` a null along the way leaves the
destination unchanged instead, as a null leaf does. A `Nullable<T>` struct along the way
(`Point? Origin` for `OriginX`) still isn't flattened, since reading through it needs `.Value`.
`[MapDefault]` only applies when the leaf type itself can hold null, so an `int` read through a
nullable reference falls back to `0`. A dotted `[MapProperty]` path follows the same rules.

If a destination name splits more than one valid way, the match is ambiguous and left unmapped
(`AM010`) rather than guessed. When exactly one of the candidate paths avoids nullable references,
that one is used:

```csharp
[MapTo(typeof(UserDto))]
public sealed class User
{
    public Home Home { get; set; } = new();
    public Address HomeAddress { get; set; } = new();
}

public sealed class Home
{
    public string AddressCity { get; set; } = "";
}

public sealed class Address
{
    public string City { get; set; } = "";
}

public sealed class UserDto
{
    public string HomeAddressCity { get; set; } = "";
}
```

Here `HomeAddressCity` splits two valid ways — `Home.AddressCity` and `HomeAddress.City` both
resolve — so it's left unmapped. Disambiguate by naming the specific dotted path in an explicit
`[MapProperty]` — unlike the PascalCase search above, an explicit source name is walked exactly
as written (no guessing, so no ambiguity), and it isn't restricted to a top-level property name:

```csharp
[MapTo(typeof(UserDto))]
[MapProperty(typeof(UserDto), "HomeAddress.City", nameof(UserDto.HomeAddressCity))]
public sealed class User
{
    public Home Home { get; set; } = new();
    public Address HomeAddress { get; set; } = new();
}
```

An invalid explicit path — a segment that doesn't exist, or an intermediate segment that's
nullable (the same rule as above) — is reported as `AM021` rather than left unmapped with no
explanation. `[MapUsing]` is an alternative when the destination actually needs a *computed*
value rather than just a different source property:

```csharp
[MapTo(typeof(UserDto))]
[MapUsing(typeof(UserDto), nameof(UserDto.HomeAddressCity), nameof(ResolveHomeAddressCity))]
public sealed class User
{
    public Home Home { get; set; } = new();
    public Address HomeAddress { get; set; } = new();

    public static string ResolveHomeAddressCity(User source) => source.HomeAddress.City;
}
```

A flattened or explicitly-pathed match resolves independently in each direction, so it's **not**
auto-reversed by `GenerateReverse` — see [Reverse mappings](#reverse-mappings) below. Since the
matched chain is just a longer property-access expression, this works identically — with no extra
codegen — in both the imperative mapper and `.ProjectTo{Destination}()`'s SQL projection.

## Reverse mappings

```csharp
[MapTo(typeof(UserDto), GenerateReverse = true)]
public sealed class User { /* ... */ }
```

generates both `user.ToUserDto()` and `dto.ToUser()` from one declaration. `[MapCondition]`,
`[MapUsing]`, `[MapDefault]`, and naming-convention flattening are **not** carried over to the
reverse direction automatically, since they're tied to the original source type (or, for
flattening, can't be un-flattened back into constructing a nested object) — declare a separate
attribute on the destination type if the reverse direction needs its own.

`GenerateReverse` works the same way on `[MapFrom]`:

```csharp
[MapFrom(typeof(User), GenerateReverse = true)]
public sealed class UserDto { /* ... */ }
```

also generates both `user.ToUserDto()` and `dto.ToUser()`, still without touching `User`.

Neither `[MapTo]` nor `[MapFrom]` actually cares which of your two types is "the entity" — each
one just means "the decorated type is the source, the type argument is the destination" (for
`[MapTo]`) or "the type argument is the source, the decorated type is the destination" (for
`[MapFrom]`). So `[MapTo(typeof(User))]` placed directly on `UserDto` is equally valid, and
generates `dto.ToUser()` — a DTO-to-entity direction, useful for a create/update command that
populates an entity from an incoming DTO:

```csharp
[MapTo(typeof(User))]
public sealed class UserDto { /* ... */ }
```

If you want both directions declared entirely on the DTO, without `GenerateReverse` tying them
to one shared set of customization attributes, combine `[MapFrom]` and `[MapTo]` on the same
type instead — each direction gets its own `[MapProperty]`/`[MapCondition]`/etc. if they need to
differ:

```csharp
[MapFrom(typeof(User))]  // user.ToUserDto()
[MapTo(typeof(User))]    // dto.ToUser()
public sealed class UserDto { /* ... */ }
```

With this combined form, `[MapProperty]` (and the other customization attributes) needs a little care: both
`[MapFrom(typeof(User))]` and `[MapTo(typeof(User))]` share the same `typeof(User)` argument, which is all
`[MapProperty]` uses to figure out which declaration it belongs to — so **each direction needs its own
`[MapProperty]`, written with the property names in that direction's order**:

```csharp
[MapFrom(typeof(User))]
[MapProperty(typeof(User), nameof(User.Email), nameof(EmailAddress))]   // User -> UserDto
[MapTo(typeof(User))]
[MapProperty(typeof(User), nameof(EmailAddress), nameof(User.Email))]   // UserDto -> User
public sealed class UserDto
{
    public string EmailAddress { get; set; } = "";
}
```

The two don't collide — internally each is keyed by its `destinationProperty` argument (`"EmailAddress"` vs
`"Email"`), and every direction's resolver only ever looks up the one matching the property it's actually
trying to fill in on *its own* destination type; the other entry just goes unused for that direction. But if
you forget the second, oppositely-oriented `[MapProperty]`, the direction that's missing it doesn't error —
it silently falls back to exact-name matching, finds nothing, and reports `AM001` instead of applying the
rename you probably wanted on both sides.

If the rename is symmetric — which it usually is, `Email` ↔ `EmailAddress` either way — this is more setup
than you need: a single declaration with `GenerateReverse = true` (as in the previous example) auto-reverses
`[MapProperty]`'s source/destination for the synthesized reverse direction, so one attribute covers both
directions. Reach for the combined `[MapFrom]`+`[MapTo]` form only when the two directions genuinely need
independent configuration.

## Naming the generated methods

The mapping method is named `To{Dest}` after the destination's type name, and C# tells the
overloads apart by their source type. When one source maps to two destinations that share a name
in different namespaces, both would be `ToEntry()` on the same source, which won't compile. The
generator reports this as `AM042` and skips the second mapping. Name one of them with `MethodName`:

```csharp
[MapTo(typeof(Domain.Entry))]                             // entry.ToEntry()
[MapTo(typeof(Data.Entry), MethodName = "ToDataEntry")]   // entry.ToDataEntry()
public sealed class Entry { /* ... */ }
```

The two-argument overload uses the same name (`entry.ToDataEntry(existing)`), and the SQL
projection is named `Project{MethodName}` (`query.ProjectToDataEntry()`). Nested and collection
properties, `[MapInclude]`, the dispatcher, interceptors, and referencing projects all call the
custom name. `ReverseMethodName` names the method `GenerateReverse` adds. `MethodName` and
`ReverseMethodName` work the same way on `[MapFrom]` and `[MapBetween]`. A name that isn't a valid
C# identifier is reported as `AM041`, and the default name is used.

## Polymorphic mapping

If your source type has an inheritance hierarchy and you want a runtime-derived instance to
produce a correspondingly richer DTO — a `Dog` should map to a `DogDto` carrying `Breed`, not a
base `AnimalDto` that's missing it — declare one `[MapInclude]` per derived pair on the base
mapping:

```csharp
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto))]
[MapInclude(typeof(AnimalDto), typeof(Cat), typeof(CatDto))]
public class Animal
{
    public string Name { get; set; } = "";
}

[MapTo(typeof(DogDto))]
public class Dog : Animal
{
    public string Breed { get; set; } = "";
}

[MapTo(typeof(CatDto))]
public class Cat : Animal
{
    public bool IsIndoor { get; set; }
}

public class AnimalDto
{
    public string Name { get; set; } = "";
}

public class DogDto : AnimalDto
{
    public string Breed { get; set; } = "";
}

public class CatDto : AnimalDto
{
    public bool IsIndoor { get; set; }
}
```

`animal.ToAnimalDto()` now dispatches on the source's runtime type: a `Dog` instance produces a
`DogDto`, a `Cat` instance produces a `CatDto`, and anything else falls back to the plain
`AnimalDto` mapping. `[MapInclude]`'s three arguments are the base mapping's own destination type
(needed since `[MapTo]` allows more than one destination per source), the derived source type,
and the derived destination type.
Each derived pair (`Dog`/`DogDto`, `Cat`/`CatDto`) needs its own ordinary `[MapTo]`/`[MapFrom]`
declaration — `[MapInclude]` only wires an already-declared mapping into the base type's dispatch,
it doesn't declare one itself; a pair with no mapping of its own is `AM026`. Both the derived
source and derived destination must derive from the base mapping's own source/destination —
checked independently, so a derived source that's correctly related but whose derived
destination *isn't* still reports `AM025`, same as the reverse. Naming the same derived source in
more than one `[MapInclude]` is `AM029`; only the last one is used, since two identical switch
arms would otherwise fail to compile.

Deeper hierarchies (`Puppy : Dog : Animal`) work in two ways, and both can be mixed:
- Chained: `Animal` includes `Dog`, and `Dog`'s own mapping includes `Puppy`. `ToAnimalDto()`
  dispatches to `ToDogDto()`, which dispatches to `ToPuppyDto()`.
- Direct: `Animal` includes `Puppy` itself. The switch arms are ordered most-derived first, so a
  `Puppy` never stops at a `Dog` arm.

The generic dispatcher and `IMapper` follow both: `GeneratedMappings.Map<AnimalDto>(puppy)`
produces a `PuppyDto` either way.
one is used, since two identical switch arms would otherwise fail to compile.

Like `[MapProperty]`/`[MapCondition]`/`[MapUsing]`/`[MapDefault]`, `[MapInclude]` can also be
declared alongside `[MapFrom]` on the destination side instead of alongside `[MapTo]` on the
source — in that case its first argument names the *source* type (matching `[MapFrom]`'s own
argument), not the destination:

```csharp
[MapFrom(typeof(Animal))]
[MapInclude(typeof(Animal), typeof(Dog), typeof(DogDto))]
public class AnimalDto { /* ... */ }
```

### Interface and abstract bases

The base source and destination may be interfaces or abstract classes. An interface can't carry
attributes, so declare such a mapping with `[MapBetween]` on a configuration class, or with
`[MapFrom]` on the destination:

```csharp
public static class ItemMaps
{
    [MapBetween(typeof(IItemModel), typeof(Item))]
    [MapInclude(typeof(Item), typeof(NoteModel), typeof(Note))]
    [MapInclude(typeof(Item), typeof(LinkModel), typeof(Link))]
    public static class ItemMap { }

    [MapBetween(typeof(NoteModel), typeof(Note))]
    public static class NoteMap { }

    [MapBetween(typeof(LinkModel), typeof(Link))]
    public static class LinkMap { }
}
```

With an abstract or interface destination there's nothing to build for a source that matches no
include, so `ToItem()` throws `InvalidOperationException` for it, and the projection selects
`null` for it.

### Updating an existing instance

`To{Dest}(source, destination)` is generated for a polymorphic mapping too, as long as every
derived mapping has a two-argument overload itself (otherwise `AM027`). It updates the existing
instance through the derived mapping that matches the source's runtime type:

```csharp
Item existing = db.Items.Find(id);      // a tracked Note
itemModel.ToItem(existing);             // updates that same Note in place
```

When the existing instance isn't of the type the source maps to (a `LinkModel` for an existing
`Note`), it throws `InvalidOperationException` by default and leaves the instance alone. With EF
Core that's the safe choice: silently swapping a tracked entity for a new object under the same key
causes tracking conflicts or orphaned rows. Set `OnTypeMismatch = TypeMismatchBehavior.Replace` on
the `[MapTo]`/`[MapFrom]`/`[MapBetween]` to get a new instance of the right type returned instead.
Then use the return value: a keyed collection update (`[MapCollectionKey]`) or
`UpdateNestedInPlace` puts the new instance in place of the old one for you (at the same index, when
the collection is an `IList<T>`).

For a tree where items can move between collections, matching per collection isn't enough: a
moved item would be removed in one place and recreated in the other. Use a `MatchPool` (see
"Moving items between collections" below).

`ProjectTo{Dest}()` is polymorphic too. The projection is a chain of type tests, most-derived
first, which EF Core translates to discriminator checks (TPH) or joined-table checks (TPT):

```csharp
source => source is Dog
    ? (AnimalDto)new DogDto { Name = ((Dog)source).Name, Breed = ((Dog)source).Breed }
    : new AnimalDto { Name = source.Name }
```

The same chain is used wherever the polymorphic mapping appears inside another projection: a
nested `AnimalDto` property or a `List<AnimalDto>` element. Every derived type's mapped columns
are selected. This is verified against SQLite for TPH and TPT hierarchies, at the top level, as
a nested reference and inside a collection. If any derived mapping can't be projected itself
(e.g. a self-referencing cycle), the polymorphic projection isn't generated (`AM028`); use the
imperative `To{Dest}()` after materializing the query instead.

The generic dispatcher (`GeneratedMappings.Map<TDestination>(source)`, `IMapper.Map(...)`)
supports polymorphic dispatch too: a `Dog` handed in as a plain `object`/`Animal` still produces a
`DogDto`, resolved by the source's actual runtime type, not whatever static type the caller
happened to use.

`GenerateReverse` isn't supported together with `[MapInclude]` (`AM024`) — reversing a type-switch
has no runtime-type signal to switch back on without a discriminator property. Declare a separate
reverse `[MapTo]`/`[MapFrom]` by hand if you need one.

`MaxDepth` also isn't supported together with `[MapInclude]` — reported the same way as combining
it with a positional record or `init`-only destination (`AM020`, "MaxDepth has no effect"). Take
that warning seriously here specifically: unlike most `AM020` cases, which are genuinely inert,
ignoring it on a polymorphic mapping with an actually-cyclic runtime graph crashes with an
uncatchable `StackOverflowException` — the depth guard is silently never applied to the
base-case fallback, so nothing stops the recursion.

### Sharing the base mapping's configuration

By default each derived mapping is independent, so `[MapProperty]`, `[MapUsing]`,
`[MapCondition]`, `[MapDefault]` and `[MapCollectionKey]` declared for `Animal → AnimalDto` would
have to be repeated for `Dog → DogDto` and `Cat → CatDto`. Set `InheritConfiguration` to reuse
them:

```csharp
[MapTo(typeof(AnimalDto))]
[MapInclude(typeof(AnimalDto), typeof(Dog), typeof(DogDto), InheritConfiguration = true)]
[MapUsing(typeof(AnimalDto), nameof(AnimalDto.Owner), nameof(ResolveOwner))]
public class Animal
{
    public int OwnerId { get; set; }
    public static string ResolveOwner(Animal source) => /* ... */;
}

[MapTo(typeof(DogDto))] // also maps Owner through Animal.ResolveOwner
public class Dog : Animal { }
```

- The base's methods are called as declared: `ResolveOwner(Animal)` accepts a `Dog`, and a
  condition taking `(Animal, AnimalDto?)` accepts a `DogDto`.
- A `[MapIgnore(typeof(Animal))]` on a base destination property applies to the derived mapping
  too.
- Configuration is replaced per property: if the derived mapping declares any of these attributes
  for a property, none of the base's configuration for that property is used.
- It chains across levels, whether the includes are chained or name a deeper type directly:
  when `Dog → DogDto` includes `Puppy → PuppyDto` with `InheritConfiguration = true`
  as well, `Puppy → PuppyDto` gets both `Dog`'s and `Animal`'s configuration, the nearer one
  winning per property.

### Choosing the destination by a value (`[MapIncludeWhen]`)

`[MapInclude]` switches on the source's runtime type. When one source type maps to different
destination types depending on one of its values, such as a kind or discriminator property, name a
static `bool` predicate per derived destination instead:

```csharp
[MapTo(typeof(Item))]
[MapIncludeWhen(typeof(Item), typeof(NoteItem), nameof(IsNote))]
[MapIncludeWhen(typeof(Item), typeof(LinkItem), nameof(IsLink))]
[MapTo(typeof(NoteItem))]
[MapTo(typeof(LinkItem))]
public sealed class ItemModel
{
    public ItemKind Kind { get; set; }
    // ...

    public static bool IsNote(ItemModel model) => model.Kind == ItemKind.Note;
    public static bool IsLink(ItemModel model) => model.Kind == ItemKind.Link;
}
```

`model.ToItem()` returns a `NoteItem`, a `LinkItem`, or (no predicate matching) a plain `Item`;
with an abstract destination, a source no predicate matches throws `InvalidOperationException`.

- Each derived destination needs its own mapping from the same source type (the extra `[MapTo]`s
  above), and must derive from the base destination.
- The predicate is `bool Method(TSource)`, or `bool Method(TSource, TContext)` on a mapping with a
  context, declared on the type carrying the attribute.
- Predicates are tried in declaration order, before any `[MapInclude]` type test on the same
  mapping.
- The two-argument overload updates the existing instance through the matching derived mapping and
  follows `OnTypeMismatch`, as described above. `InheritConfiguration` works as with `[MapInclude]`.
- `ProjectTo{Dest}()` needs every predicate inlined: set `InlineInProjection = true` on each
  `[MapIncludeWhen]` whose predicate is a single expression over the source. Without it, the
  mapping has no SQL projection (`AM050`).

## Init-only and record destinations

A destination with `init`-only properties (including non-positional `record` types) is built via
object-initializer syntax; the two-argument `To{Dest}(source, destination)` overload (and
`IMapper.Map(source, destination)`) simply doesn't exist for it, since you can't assign an
`init` property after construction. Use the one-argument form instead.

Positional records (`record UserDto(int Id, string Name);`) are supported too — the generator
matches the record's own constructor against already-mapped properties and calls it directly,
both imperatively and in the SQL projection.

The same goes for ordinary classes without a parameterless constructor, such as types from an
external SDK. Each constructor parameter is matched to a destination property by name, ignoring
case (`name` → `Name`), and get-only properties count, since the constructor is what sets them.
A parameter takes the value the property would get, so a `[MapUsing]` on the property supplies a
computed argument:

```csharp
[MapTo(typeof(ExternalItem))]
[MapUsing(typeof(ExternalItem), nameof(ExternalItem.Count), nameof(CountOrNull))]
public sealed class Item
{
    public string Name { get; set; } = "";
    public int Count { get; set; }

    public static int? CountOrNull(Item source) => source.Count == 0 ? null : source.Count;
}

public sealed class ExternalItem(string name, int? count)
{
    public string Name { get; } = name;
    public int? Count { get; } = count;
}
```

The property's type has to convert implicitly to the parameter's (`int` to `int?` is fine). The
constructor with the most parameters that can all be matched is used. When none can, AM006 names
the first parameter that couldn't be matched, and why.

### Building the destination with a factory (`[MapFactory]`)

When no constructor can be matched (a parameter has no corresponding property, or its argument is
computed from several source members), name a static factory method instead:

```csharp
[MapTo(typeof(ExternalItem))]
[MapFactory(typeof(ExternalItem), nameof(Create))]
public sealed class Item
{
    public string Name { get; set; } = "";
    public int Size { get; set; }
    public string Label { get; set; } = "";

    public static ExternalItem Create(Item source)
        => new ExternalItem(source.Name, source.Size == 0 ? null : source.Size);
}
```

The generated `ToExternalItem()` calls `Item.Create(source)` and then maps the destination's
settable properties as usual (`Label` here), honoring `[MapProperty]`, `[MapUsing]`,
`[MapCondition]` and `[MapIgnore]`. `[MapIgnore]` a settable property the factory sets itself.

- The signature is `static TDestination Method(TSource source)`, or with the mapping's context as a
  second parameter. It's declared on the type carrying the mapping attribute (the configuration
  class for `[MapBetween]`), so the destination never needs an attribute. It may return a type
  derived from the destination.
- Get-only, `init`-only and `required` properties are left to the factory: they're not mapped and
  not reported as unmapped. The compiler already makes the factory set `required` members.
- There's no two-argument `To{Dest}(source, destination)` overload (`AM008`): the factory only
  creates instances. Nested properties, collections, `[MapInclude]`, the dispatcher and `IMapper`
  use the one-argument method like any other.
- A factory that can't be found or called is reported as `AM049`, and the mapping falls back to the
  destination's constructor.

By default the mapping has no SQL projection (`AM050`), and a projection that nests it leaves that
property out (`AM048`). To project it, set `InlineInProjection = true` on a factory whose body is a
single `new TDestination(...)` expression (optionally with an object initializer); its body is
spliced into the projection and the remaining properties are added to the initializer. When the
factory itself can't be translated (or takes the context), name a context-free one with
`ProjectUsing = nameof(CreateForQuery)`, which is inlined the same way.

## Guarding against cyclic object graphs

If a type maps into itself somewhere in its own graph (e.g. `Category.Parent`/`Children` both
mapping to `Category`), a genuinely cyclic *runtime* object could recurse forever with the
imperative mapper. Guard it with `MaxDepth`:

```csharp
[MapTo(typeof(CategoryDto), MaxDepth = 3)]
public sealed class Category
{
    public string Name { get; set; } = "";
    public Category? Parent { get; set; }
}
```

Once the depth limit is hit, the recursive property is left unset instead of continuing. Defaults
to `0` (unlimited — safe for a non-cyclic tree, but only guards *direct* self-reference within
one `[MapTo]` declaration, not a cycle spanning two different declared mappings).

## Strict projections

Some properties can't go into a SQL projection, so the generator leaves them out and the projected
object keeps that property's default value. By default each one is an informational diagnostic,
easy to miss:

- a `[MapCondition]` without `IncludeInProjection = true` (`AM005`);
- an automatic `enum` → `string` conversion for a `[Flags]` enum or one whose members share a value (`AM022`);
- an `ImmutableArray<T>`/`ObservableCollection<T>` destination (`AM023`);
- a `[MapUsing]` converter that takes the mapping context (`AM034`);
- a nested mapping from a referenced project that has no projection itself (`AM040`).

When the projection can't be generated at all, that's `AM002` (cyclic graph) or `AM028`
(polymorphic mapping).

`StrictProjection = true` turns each of these into a build error. A property that's left out
reports `AM045`; a projection that isn't generated at all reports `AM046`:

```csharp
[MapTo(typeof(OrderDto), StrictProjection = true)]
public sealed class Order
{
    public int Id { get; set; }
    public List<Line> Lines { get; set; } = new();
}
```

The check covers the nested mappings inlined into that projection too. If `Line` → `LineDto`
converts a `[Flags]` enum to string, the `Order` mapping above reports `AM045` for `LineDto.State` at
its own `[MapTo]`, and the message names the projection it came through. It's on `[MapFrom]` and
`[MapBetween]` as well, and a `GenerateReverse` mapping is strict in both directions.

To make every mapping in a project strict, set the MSBuild property:

```xml
<PropertyGroup>
  <AnvilMapStrictProjection>true</AnvilMapStrictProjection>
</PropertyGroup>
```

A mapping that sets `StrictProjection = false` itself is exempt. Use that for one whose gaps you
accept, such as a view model that's only ever mapped in memory.

Strict mode is about columns that are silently missing. A `[MapUsing]` converter that isn't
inlined still turns into a method call in the projection, which EF Core either evaluates on the
client (in the final `Select`) or rejects. Strict mode doesn't flag those; use
`InlineInProjection` or `ProjectUsing` to keep them translatable.

## Inspecting the generated code

The generated code isn't written to disk by default: the generator hands it to the compiler in
memory, so there's nothing to commit. To write it out so you can read it, add:

```xml
<PropertyGroup>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  <CompilerGeneratedFilesOutputPath>Generated</CompilerGeneratedFilesOutputPath>
</PropertyGroup>
<ItemGroup>
  <Compile Remove="$(CompilerGeneratedFilesOutputPath)/**/*.cs" />
</ItemGroup>
```

then look under `Generated/AnvilMap.Generator/.../GeneratedMappings.g.cs` after building. The
`Compile Remove` line matters: without it, the next build compiles the written-out copy as well and
fails with duplicate type definitions. Add the folder (`Generated/`) to `.gitignore` too, so it
isn't committed. `samples/AnvilMap.Sample` in this repo already does all of this — it's a good
place to see real generated output for a project with nested objects, collections, conditions,
and a SQL projection all together.

**Code analysis and coverage tools.** The generated file starts with `// <auto-generated />` and
is named `*.g.cs`, which analyzers such as SonarQube/SonarCloud treat as generated code and skip by
default. Every generated type is also marked `[GeneratedCode]` and `[ExcludeFromCodeCoverage]`, so
coverage tools (coverlet, Microsoft code coverage) leave it out of your coverage numbers. If you
write the files to disk as above, they live in your project folder; the Sonar scanner skips
git-ignored files by default, and `sonar.exclusions=**/Generated/**` makes sure of it.

## Diagnostics

The generator reports build-time diagnostics instead of failing silently or throwing at runtime:

| ID | Severity | Meaning |
|---|---|---|
| AM001 | Info | Destination property has no matching source and was left unmapped. Add `[MapProperty]` or `[MapIgnore]`. |
| AM002 | Info | The SQL projection was skipped because the mapping graph is cyclic; the imperative method is still generated. |
| AM003 | Error | Incompatible property types — no implicit conversion and no nested mapping declared. |
| AM004 | Error | `[MapCondition]` references a method that doesn't exist or has the wrong signature. |
| AM005 | Info | A `[MapCondition]`-gated property was left out of the SQL projection (still honored by the imperative mapper); set `IncludeInProjection` to keep it. |
| AM006 | Warning | The destination has no usable constructor (no parameterless constructor, and no constructor whose parameters all resolve to mapped, unconditioned properties) — the mapping was skipped entirely. The message names the first parameter that couldn't be matched. |
| AM007 | Warning | `[MapCondition]` on an `init`-only destination property isn't supported — the property was left out. |
| AM008 | Info | The two-argument `To{Dest}(source, destination)` overload was omitted because the destination has `init`-only properties or is built through a constructor (e.g. a positional record) or a `[MapFactory]` method. |
| AM009 | Error | `[MapUsing]` references a method that doesn't exist or has the wrong signature/return type. |
| AM010 | Warning | A destination property's name matched more than one valid naming-convention-flattening path — left unmapped rather than guessed. Add a `[MapProperty]` naming the specific dotted path (e.g. `"HomeAddress.City"`) to state which one. |
| AM011 | Warning | The same source/destination pair was declared more than once (`[MapTo]` and/or `[MapFrom]`, including a `GenerateReverse`-implied pair colliding with an explicit declaration). Only the last one encountered is used. |
| AM012 | Warning | A `[MapCondition]`, `[MapUsing]`, `[MapDefault]`, or `[MapProperty]` targets a property that a `[MapIgnore]` already excludes from this same mapping, so the configuration is never consulted. Remove it, or scope the `[MapIgnore]` to a different source type. |
| AM013 | Error | A `required` destination property has no resolved mapping and was left unset — the generated method will fail to compile (`CS9035`). Add a matching source property, a `[MapProperty]` override, a `[MapDefault]`, or remove `required`. |
| AM014 | Warning | A `[MapCondition]` targets a `required` destination property, which isn't supported — a required member can't be conditionally left unset. Remove the `[MapCondition]`, or remove `required` (reported alongside `AM013`, since the property ends up unmapped either way). |
| AM015 | Warning | A `[MapIgnore(typeof(X))]` names a type that's never actually a source for this destination — likely a typo, or left behind after a rename. It has no effect. |
| AM016 | Info | A property has redundant `[MapIgnore]` attributes — an unscoped one alongside a scoped one, or the same source type named more than once. |
| AM017 | Warning | The same destination property is targeted by more than one `[MapProperty]`, `[MapCondition]`, `[MapUsing]`, or `[MapDefault]` in this mapping — only the last one encountered is used. Remove all but one, or make sure they agree. |
| AM018 | Error | A `Nested`/`Enumerable` property's own mapping was itself skipped (e.g. by `AM006`), so there's no generated method to call — the generated code will fail to compile. Fix whatever skipped that mapping (see its own diagnostic), or add a `[MapIgnore]` here. |
| AM019 | Warning | A `[MapDefault]` has no effect: it targets a nested/enumerable property, its value isn't a literal Roslyn can express as an attribute constant, or the property's type can't hold `null`. Remove it, or see `MapDefaultAttribute`'s documentation for what it supports. |
| AM020 | Warning | `MaxDepth` has no effect: either the destination isn't built via plain mutable-property assignment (a positional record, one with `init`-only properties, or a polymorphic `[MapInclude]` mapping, none of which support the depth-guard mechanism), or no property on the mapping is actually self-recursive. |
| AM021 | Warning | An explicit `[MapProperty]` source name doesn't resolve — a plain name that isn't a top-level source property, a dotted path with a segment that doesn't exist, or one with a `Nullable<T>` struct as an intermediate segment. Check for a typo, or update the `[MapProperty]` if the source changed. |
| AM022 | Info | An automatic `enum` → `string` conversion was left out of the SQL projection because the enum is `[Flags]` or has members that share a value, so the projection can't reproduce `.ToString()`. The imperative mapper still applies it. |
| AM023 | Info | An `ImmutableArray<T>`/`ObservableCollection<T>` destination property was left out of the SQL projection — not confirmed translatable by SQL query providers. The imperative mapper still materializes it. |
| AM024 | Warning | `GenerateReverse` was combined with `[MapInclude]`, which isn't supported — reversing a type-switch has no runtime-type signal to switch back on without a discriminator property. The forward mapping is still generated. |
| AM025 | Error | A `[MapInclude]`'s derived source/destination type doesn't derive from the base mapping's own source/destination — that include was skipped. |
| AM026 | Error | A `[MapInclude]`'s derived pair has no `[MapTo]`/`[MapFrom]` declaration of its own — that include was skipped. |
| AM027 | Info | The two-argument `To{Dest}(source, destination)` overload was omitted for a polymorphic `[MapInclude]` mapping because a derived mapping (or the base) has none itself. |
| AM028 | Info | A polymorphic `[MapInclude]` mapping's SQL projection wasn't generated because one of its derived mappings (or the base mapping) can't be projected. |
| AM029 | Warning | The same derived source type is named by more than one `[MapInclude]` on this mapping — only the last one is used. |
| AM030 | Warning | A `[MapUsing]`'s `InlineInProjection = true` couldn't inline the converter's body (not a single expression, or it references something that can't be safely inlined) — the projection falls back to a method call instead. |
| AM031 | Error | A `[MapCollectionKey]` can't be applied — the property isn't a mapped element collection, its type doesn't support `Add`/`Remove`, a key property is missing or its types don't convert, or the element (or owning) mapping has no two-argument overload to update existing items with. The message gives the specific reason. |
| AM032 | Info | A mapping sets `UpdateNestedInPlace`, but a nested property is still replaced, because its destination is a value type or the nested mapping has no two-argument overload. |
| AM033 | Error | A nested, collection-element or `[MapInclude]` mapping declares a `Context` that the calling mapping can't pass on: it has no `Context`, or one that isn't implicitly convertible. |
| AM034 | Info | A property is left out of the `ProjectTo{Dest}` projection because its `[MapUsing]` converter takes the mapping context and has no `ProjectUsing` method. |
| AM036 | Info | A property on a `SkipNullSourceValues` mapping has a `[MapDefault]`, so a null source value is replaced by the default instead of being skipped. |
| AM037 | Warning | A `[MapCondition]` sets `IncludeInProjection`, but its method takes the destination or the mapping context, or its body can't be inlined — the property is left out of the projection (`AM005`). |
| AM038 | Error | A `[MapUsing]` or `[MapCondition]` method, or a type containing it, is `private` or `protected`, so generated code can't call it — the property is skipped. Make it `internal` or `public`. |
| AM039 | Warning | A `[MapIgnoreProperty]` names a property the destination doesn't have. |
| AM040 | Info | A nested or element property uses a mapping from a referenced project that has no SQL projection of its own (e.g. `AM002` there), so it was left out of this projection too. The imperative mapper still maps it. |
| AM041 | Error | A `MethodName` or `ReverseMethodName` isn't a valid C# identifier. The default `To{Dest}` name is used instead. |
| AM042 | Error | Two mappings from the same source type would generate the same method name, e.g. two destinations named `Entry` in different namespaces. The second one is skipped; set `MethodName` on one of them. |
| AM043 | Warning | `ReverseMethodName` is set without `GenerateReverse`, so it has no effect. |
| AM044 | Error | A `[MapInclude]`'s derived mapping wasn't generated itself (e.g. `AM006`), so the include was dropped. |
| AM045 | Error | A property is left out of the SQL projection of a mapping with `StrictProjection` (or `AnvilMapStrictProjection`) set, for one of the reasons `AM005`, `AM022`, `AM023`, `AM034`, `AM040` and `AM048` describe. Reported instead of that diagnostic, once per property, at the strict mapping's attribute. See "Strict projections". |
| AM046 | Error | No SQL projection could be generated for a strict mapping (a cyclic graph, `AM002`, a polymorphic mapping, `AM028`, or a required property a projection can't set, `AM047`). |
| AM047 | Warning | No SQL projection was generated because a `required` destination property can't be set in one (for one of the reasons `AM005`, `AM022`, `AM023`, `AM034`, `AM040` describe, or because its own mapping has no projection). A projection without it wouldn't compile (`CS9035`); the in-memory mapping still sets it. Give the property a projectable value (e.g. `[MapUsing]` with `ProjectUsing`), or remove `required`. |
| AM048 | Info | A nested or collection property is left out of the SQL projection because its own mapping has no projection (`AM047` or `AM050`). The in-memory mapper still maps it. |
| AM049 | Error | A `[MapFactory]` method can't be used: no static method with the expected signature, or it's private or protected. The factory is ignored and the mapping falls back to the destination's constructor. |
| AM050 | Info | A mapping has no SQL projection: its `[MapFactory]` isn't inlined (`InlineInProjection` or `ProjectUsing`), takes the context, or isn't a single `new T(...)` expression; a `[MapIncludeWhen]` predicate isn't inlined (`InlineInProjection`) or takes the context; or a derived mapping it includes has no projection. |
| AM051 | Error | A `[MapIncludeWhen]` can't be used: the derived destination doesn't derive from the mapping's destination, there's no mapping from the source to it, or there's no accessible static `bool` predicate with the expected signature. The include is skipped. |

AM001, AM004, and AM009 have one-click IDE code fixes, included automatically alongside the
generator itself — no separate package reference needed.

### Tuning diagnostic severity

Any `AMxxx` diagnostic above can be reconfigured per project via a plain `.editorconfig` entry —
turn an `Info` up to something you'll actually notice, or silence one you've decided not to act on:

```editorconfig
[*.cs]
dotnet_diagnostic.AM001.severity = suggestion
dotnet_diagnostic.AM010.severity = error
dotnet_diagnostic.AM019.severity = none
```

`severity` accepts `error`, `warning`, `suggestion`, `silent`, or `none` (fully disabled). This is
standard `.editorconfig`/Roslyn behavior, not anything AnvilMap-specific — the same syntax works
for any analyzer's diagnostics, `AMxxx` or otherwise.

A `[*.cs]` section only applies to a diagnostic that points at a file. The projection diagnostics
(`AM002`, `AM005`, `AM022`, `AM023`, `AM028`, `AM034`, `AM040`, `AM045`, `AM046`) point at the
mapping's attribute, and `AM041`/`AM042` at its type. Most others have no source location yet;
set their severity in a global config file (`.globalconfig` with `is_global = true`) instead.

## Multi-project solutions

Every project that declares mappings gets its own generated class, so a solution can declare
mappings in several projects, for example a domain library and the web app that references it.

- **Extension methods work across projects.** Code in the app can call `address.ToAddressDto()`
  even when that mapping is declared in a referenced library.
- **Nested properties and collection elements can use a referenced project's mapping.** If the
  library declares `Address → AddressDto`, the app's `User → UserDto` maps
  `User.HomeAddress → UserDto.HomeAddress` and `List<Address> → List<AddressDto>` by calling the
  library's generated method. `UpdateNestedInPlace` and `[MapCollectionKey]` work too, when the
  library's mapping has a two-argument overload.
- **SQL projections include them too.** The library exposes each projection as an expression, and
  the app's `ProjectTo{Dest}()` splices it in where the nested property or element is, so the
  query provider sees one expression, as if the mapping were declared in the app. This happens
  once, when the app's projection is first used. The exception is a library mapping that has no
  projection of its own (e.g. a cyclic graph, `AM002`): that property is left out of the app's
  projection and reported as `AM040` (Info).
- **The dispatcher, `IMapper` and `AddAnvilMap()` in a project cover its own mappings and those
  of every project it references**, so register `IMapper` once in the composition root. A project
  that references mapping projects but declares none of its own still gets a dispatcher and
  `AnvilMapService` for them.
- `GeneratedMappings` and `AnvilMapService` are `internal`, so another project can't name your
  `AnvilMapService` type directly. Pass it around as `IMapper` instead. (With `InternalsVisibleTo`
  between two projects that both declare mappings, each sees the other's internal copies: you get a
  CS0436 warning, and `AddAnvilMap()` becomes ambiguous, so register `AnvilMapService` directly.)
- A mapping that takes a [mapping context](#passing-a-mapping-context) isn't used for a
  referenced project's nested properties; declare it in the referencing project instead.

## Native AOT

Everything the generator emits — the imperative `To{Dest}()` methods, the dispatcher, `IMapper` —
is plain, direct C# with no reflection at runtime, so it publishes and runs correctly under Native
AOT (`dotnet publish -p:PublishAot=true`). `AnvilMap.Abstractions`'s net8.0 target opts into
`<IsAotCompatible>true</IsAotCompatible>`, turning on the trimmer/AOT analyzer's build-time
warnings. `samples/AnvilMap.Sample.Aot` is a small, EF-Core-free console app that's actually
published with `PublishAot=true` and run — including calling `.Compile()` on a generated
projection field directly, exactly what `IQueryable.Select()` does under the hood for an in-memory
provider — to confirm this rather than just assert it.

**One caveat:** building `{Source}To{Destination}Projection` means compiling an object-initializer
inside an `Expression<Func<...>>`, and the C# compiler does that by calling
`Expression.Bind(MethodInfo, Expression)` under the hood. That method is marked
`[RequiresUnreferencedCode]`, so it trips an `IL2026` trim warning — not a AnvilMap bug,
just what happens whenever you build a member-init expression tree. It only comes up for
destinations that actually need an object-initializer, though: if the destination's constructor
already covers every mapped property (a positional record, say), the projection compiles to a
plain `Expression.New(ctor, args)` and there's nothing to warn about.

For the destinations where it does come up (plain mutable classes, the usual case), the generator
handles it for you: the projections are built in generated groups of up to 50, each in a nested
class whose static constructor is tagged with
`[DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, typeof(Dest))]` for that
group's destinations —
telling the trimmer directly to keep those properties instead of hoping nothing else strips
them — plus `[UnconditionalSuppressMessage("Trimming", "IL2026", ...)]` to clear the now-safe
warning. If nothing in your mapping actually needs this, neither attribute shows up.

Both attributes are absent below net6 (netstandard2.0 included) — emitting them unconditionally
would break compilation for exactly those consumers, so like `FrozenDictionary` and `#nullable`/`!`
elsewhere, this is gated by asking the consumer's own `Compilation` whether the type resolves
(`ConsumerCapabilities.CanSuppressTrimWarnings`), not assumed from a TFM name.

## Interceptor-based dispatch (C# 14)

On a consumer targeting C# 14 (.NET 10+), a call to the generic dispatcher written with both type
arguments given explicitly —

```csharp
UserDto dto = GeneratedMappings.Map<User, UserDto>(user);
```

— that the generator can see at compile time gets redirected via a C# interceptor straight to the
concrete `source.ToDest(...)` method, skipping the `FrozenDictionary` lookup entirely for that
call site. Measured on a flat mapping shape: the one-arg case lands statistically tied with
calling the extension method directly (down from ~1.7x its overhead), and the two-arg case
(already allocation-free, since it populates an existing instance) does better still.

This never applies to `IMapper.Map<TSource,TDestination>(...)` calls, even on C# 14 — interceptors
redirect by source *location*, not by the runtime type behind the receiver, so intercepting an
interface-typed call would silently bypass a mocked/faked `IMapper` in tests. `IMapper` stays
exactly as fast (and exactly as mockable) as it's always been; only a direct call naming
`GeneratedMappings` gets the fast path. It also never applies to the type-erased
`Map<TDestination>(object source)` overload (only the destination is statically known there) or to
a call written with open generic type parameters from an enclosing generic method — both fall back
to the untouched dictionary dispatch, always correctly.

Nothing to opt into: this is automatic, gated per-consumer on the same dynamic-capability-detection
pattern as `FrozenDictionary`/`#nullable` above, and the NuGet package ships a `buildTransitive`
props file that configures the one MSBuild property (`InterceptorsNamespaces`) this needs — no
manual `.csproj` edits required.

## What it doesn't do

Straightforward entity↔DTO shapes are the target use case. Not supported: dictionary mapping,
async mapping, or before/after-map hooks. Converters are static and services are never resolved
at runtime; pass them in through a mapping context (see "Passing a mapping context" above).
`MaxDepth` only guards direct self-reference, not a cycle spanning two different `[MapTo]`
declarations.
