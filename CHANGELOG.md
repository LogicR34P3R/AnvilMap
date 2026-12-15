# Changelog

All notable changes to this project are documented here. Format based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/); this project adheres to
[Semantic Versioning](https://semver.org/).

## [3.1.0] - 2026-12-15

### Added

- `[MapCollectionKey(..., OnNullSource = NullSourceBehavior.TreatAsEmpty)]`: a `null` source
  collection is treated as empty, so existing items are removed (or kept with
  `OnUnmatched = Keep`) while the collection object stays. The default, `LeaveUnchanged`, keeps
  today's behavior.
- `[MapCollectionKey(..., DuplicateKeys = DuplicateKeyBehavior.MatchInOrder)]`: duplicate keys on
  either side are matched in collection order, each existing item at most once, instead of
  throwing. Same result as an equivalent `MatchUsing`, with a dictionary lookup.
- `[MapFactory(typeof(Dest), nameof(Create))]`: build the destination with a static factory method
  (optionally taking the context) instead of a constructor, for types such as external SDK types
  whose constructor can't be matched. Settable properties are still mapped after it. The SQL
  projection inlines the factory with `InlineInProjection = true`, or another factory named in
  `ProjectUsing`. New diagnostics AM049 (unusable factory) and AM050 (no projection).
- `MatchPool<TKey, TItem>` and `[MapCollectionKey(..., Pool = ...)]`: keyed collections across a
  whole tree take existing items from a shared pool in the mapping context, so an item that moved
  to another collection is updated in place instead of being recreated. Unknown keys throw; new
  items are recognized by a default key or an `IsNew` method.
- `[MapCollectionKey(..., Rebuild = true)]` rebuilds the collection in source order, and
  `ParentProperty` / `OrderProperty` set each item's owner and 0-based position.
- `[MapIncludeWhen(typeof(Base), typeof(Derived), nameof(Predicate))]`: choose the derived
  destination by a static `bool` predicate over the source (such as its kind property) instead of
  the source's runtime type. Works with the two-argument update overload, `OnTypeMismatch`,
  `InheritConfiguration` and IMapper, and with `InlineInProjection = true` in `ProjectTo{Dest}()`.
  New diagnostic AM051 for an unusable declaration.

### Changed

- The generated code is cheaper to compile and to start. A plain mapping call no longer builds
  every SQL projection expression and dispatch table first: the dispatch tables are built when the
  dispatcher or `IMapper` is first used, and all projections (built in groups of 50) when the first
  one is read. At 990 mappings the first mapping call drops from ~376 ms to ~1 ms and compiling the
  generated code from ~3.7 s to ~1.9 s (measured with the new
  `benchmarks/AnvilMap.Benchmarks.Generator`). The public `...Projection` fields stay fields.
- With `OnTypeMismatch = Replace`, a keyed collection update puts the replacement at the old item's
  index when the collection is an `IList<T>`, instead of removing the old item and appending the new
  one at the end.

### Fixed

- A destination without a parameterless constructor is built through its constructor when it's an
  ordinary class too, not only a positional record. Parameters now match properties ignoring case
  (`name` → `Name`), get-only properties set by the constructor are mapped as its arguments, and a
  property whose type converts implicitly to the parameter's (`int` → `int?`) is accepted. Such
  types (e.g. from an external SDK) were previously skipped with AM006. AM006 now names the first
  parameter that couldn't be matched, and why.
- A `required` destination property that a SQL projection can't set (e.g. mapped by a `[MapUsing]`
  converter that takes the context) no longer produces a projection that fails to compile with
  CS9035. That mapping gets no projection, reported by the new warning AM047 (AM046 under
  `StrictProjection`); a projection that nests it leaves the property out (new Info AM048), or is
  itself skipped when that property is required too. The in-memory mapping is unchanged.
- `[MapUsing(InlineInProjection = true)]` on a converter whose body creates an object with an
  initializer (`new Span { From = source.Start }`) crashed the generator or qualified the
  initializer's member names; the type is now qualified as a type and the member names are left
  alone.

## [3.0.1] - 2026-12-14

Patch release with no API changes.

### Changed

- Every generated type is marked `[GeneratedCode("AnvilMap.Generator", "<version>")]` and
  `[ExcludeFromCodeCoverage]`, so code analysis and coverage tools (e.g. SonarQube, coverlet,
  Microsoft code coverage) recognize it as generated and leave it out of coverage numbers.

### Fixed

- USAGE.md's "Inspecting the generated code" setup was missing the `Compile Remove` line, without
  which the next build compiles the written-out files a second time and fails with duplicate types.
  It now also says to git-ignore the output folder.

## [3.0.0] - 2026-12-14

Breaking changes: `IMapper` has three new members, and the `[MapCollectionKey]` key properties are
now arrays. See **Changed** below for what is and isn't affected. Building needs the .NET 10 SDK;
projects can still target older frameworks.

### Added

- `MethodName` and `ReverseMethodName` on `[MapTo]`, `[MapFrom]` and `[MapBetween]`, to name the
  generated `To{Dest}()` method (and its `Project{MethodName}()` projection) when one source maps
  to two destinations with the same type name.
- `ProjectedTo<TDestination>()` on `IQueryable` and `IMapper`: the generated SQL projection picked
  by the query's element type, for generic code (e.g. CQRS query handlers) that only knows the
  view model type. Covers referenced projects' mappings too. AOT-safe: a lookup table of the
  generated projections, no reflection.
- Composite keys for `[MapCollectionKey]`: pass arrays of source and destination key properties to
  match items on several properties at once.
- `[MapCollectionKey(..., MatchUsing = nameof(Method))]`, matching items with a `static bool`
  method (optionally taking the mapping context) for comparisons that aren't plain key equality.
- `[MapInclude]` accepts an interface or abstract class as the base source or destination. With an
  abstract destination, a source that matches no include throws `InvalidOperationException`.
- A polymorphic `[MapInclude]` mapping now gets the two-argument `To{Dest}(source, destination)`
  overload, updating the existing instance through the derived mapping for the source's runtime
  type. When the existing instance has the wrong runtime type it throws by default;
  `OnTypeMismatch = TypeMismatchBehavior.Replace` returns a new instance instead, which keyed
  collection updates and `UpdateNestedInPlace` put in place of the old one.
- `IMapper.Map<TDestination>(source, context)` and `IMapper.Map(source, destination, context)`, so
  mappings declared with a `Context` are reachable through `IMapper` and the generic dispatcher.
  Mappings without a `Context` ignore it.
- Null-safe flattening: a flattened path (`CustomerAddressCity`) or dotted `[MapProperty]` path
  can now go through nullable references (`Customer? Customer`). Each is checked for null first,
  falling back to the `[MapDefault]` value or `default`, in both the in-memory mapper and the
  projection. Previously such a property wasn't mapped (`AM001`/`AM021`). A `Nullable<T>` struct
  along the way still isn't supported.
- SQL projections include nested properties and collection elements that use a mapping from a
  referenced project. The referenced projection expression is spliced into this project's
  projection when it's first used, so the query provider sees one expression. Previously such a
  property was left out with `AM040`, which is now only reported when the referenced mapping has
  no projection of its own.
- `StrictProjection` on `[MapTo]`, `[MapFrom]` and `[MapBetween]`, and the project-wide
  `<AnvilMapStrictProjection>true</AnvilMapStrictProjection>` MSBuild property. A property left out
  of a strict mapping's SQL projection is reported as the error `AM045`, and a projection that
  couldn't be generated as `AM046`, in place of the informational `AM002`/`AM005`/`AM022`/`AM023`/
  `AM028`/`AM034`/`AM040`. Covers nested mappings inlined into the projection.
  `StrictProjection = false` exempts one mapping in a strict project.
- `AM041` (invalid method name), `AM042` (two mappings from one source generate the same method
  name, reported instead of a `CS0111` compile error) and `AM043` (`ReverseMethodName` without
  `GenerateReverse`).

### Changed

- **Breaking:** `IMapper` has new members: `ProjectedTo<TDestination>(IQueryable)` and the two
  context overloads of `Map`. Code that only calls `IMapper` is unaffected; your own `IMapper`
  implementations (e.g. hand-written test fakes) need to add them. The generated
  `AnvilMapService` implements them.
- An automatic `enum` → `string` conversion is now part of the SQL projection instead of being
  left out (`AM022`). The projection compares the value with each member
  (`x == Status.Active ? "Active" : ...`), which EF Core translates to a SQL `CASE`, and matches
  `.ToString()`, including the number for an undefined value. `[Flags]` enums and enums whose
  members share a value are still left out with `AM022`. Projections that used to leave such a
  property at its default now select the column.
- `AM035` (context mapping not reachable through `IMapper`) is no longer reported, since it now is.
- `AM027` is only reported when a derived mapping (or the base) has no two-argument overload to
  delegate to.
- A polymorphic mapping to an abstract destination without a matching include used to emit
  `new Abstract()`, which didn't compile; an abstract destination without any `[MapInclude]` is now
  skipped with `AM006`.
- **Breaking:** `MapCollectionKeyAttribute.SourceElementKey` and `DestinationElementKey` are
  replaced by the `SourceElementKeys` and `DestinationElementKeys` arrays. Only code that reads
  these properties back through reflection is affected; attribute usages compile unchanged.

### Fixed

- A gap in a nested mapping's projection (e.g. `AM022`, `AM034`) is reported once, rather than
  once for every projection that inlines that mapping.
- The projection diagnostics now point at the mapping's attribute instead of having no location,
  so a `[*.cs]` `.editorconfig` section can change their severity.
- A `[MapInclude]` whose derived mapping wasn't generated (e.g. skipped with `AM006`) no longer
  produces a call to a method that doesn't exist (`CS1061`); the include is dropped and reported as
  `AM044`.
- An abstract or interface base destination with `[MapInclude]` no longer reports `AM001`/`AM003`
  for its own properties, since it's never constructed; each derived mapping still reports its own.
- A nullable nested source property (e.g. `Address? MailingAddress`) now projects to `null` when it
  is `null`, like the in-memory mapper. Previously the SQL projection returned an object with
  empty properties, and LINQ-to-objects threw `NullReferenceException`. Found by the new SQL
  Server test suite.
- Projection fields no longer collide when two mappings share source and destination type names
  across namespaces (e.g. `GenerateReverse` between `Domain.Entry` and `Data.Entry`). Those fields
  now get namespace-qualified names; all others keep their existing names.

## [2.0.1] - 2026-12-13

Maintenance release with no behavior changes to the generated code or the public API.

### Fixed

- Nullable-reference warnings (CS8601, CS8620) in the generator's handling of inherited
  `[MapDefault]` values.

### Security

- Bumped the benchmark-only AutoMapper dependency from 16.2.0 to 16.3.0 to address
  GHSA-gpwp-5797-mjff and GHSA-6vhm-j9h7-f9gh. Not part of the shipped packages.

## [2.0.0] - 2026-12-12

One breaking change: the generated `GeneratedMappings` and `AnvilMapService` types are now
`internal`, so several projects can declare mappings without colliding. See **Changed** below for
what is and isn't affected.

### Added

- **Keyed collection updates via `[MapCollectionKey]`.** The two-argument
  `To{Dest}(source, destination)` overload can now update a collection property in place: items
  are matched by key and mapped onto (keeping their identity, e.g. EF Core tracked entities), new
  items are added, and unmatched existing items are removed or, with
  `OnUnmatched = UnmatchedItemBehavior.Keep`, kept. New diagnostic AM031 reports declarations that
  can't be applied.
- **Update nested objects in place with `UpdateNestedInPlace = true`** on `[MapTo]`/`[MapFrom]`.
  The two-argument overload then maps each nested object onto the destination's existing instance
  instead of replacing it. New info diagnostic AM032 reports nested properties that still have to
  be replaced.
- **Typed mapping context with `Context = typeof(T)`** on `[MapTo]`/`[MapFrom]`. The generated
  methods become `To{Dest}(source, context)` and `To{Dest}(source, destination, context)`;
  `[MapUsing]` converters may take `(TSource, TContext)` and `[MapCondition]` methods may take the
  context as their last parameter, so converters can use runtime state and services passed in by
  the caller. The context flows on to nested, element and `[MapInclude]` mappings that declare
  one. New diagnostics: AM033 (Error, a called mapping needs a context the caller can't supply),
  AM034 (Info, context converter left out of a projection) and AM035 (Info, context mappings
  aren't covered by `GeneratedMappings.Map`/`IMapper`/interceptors).
- **Partial updates with `SkipNullSourceValues = true`** on `[MapTo]`/`[MapFrom]`. A source
  property whose value is `null` at runtime leaves the destination property unchanged, including
  flattened paths with a null segment, converter results, nested in-place updates and keyed
  collections. New info diagnostic AM036 reports properties whose `[MapDefault]` takes precedence.
- **Inherit base configuration with `[MapInclude(..., InheritConfiguration = true)]`.** The
  derived mapping reuses the base mapping's `[MapProperty]`, `[MapUsing]`, `[MapCondition]`,
  `[MapDefault]`, `[MapCollectionKey]` and source-scoped `[MapIgnore]`. The derived mapping's own
  attributes replace the base's per property, and inheritance chains through nested includes.
- **Multi-level `[MapInclude]` hierarchies.** A base mapping can include a type derived through
  intermediate types (`Puppy : Dog : Animal`) directly; switch arms are ordered most-derived first.
  The generic dispatcher and `IMapper` now also dispatch types reached through chained includes
  (`Animal` includes `Dog`, `Dog` includes `Puppy`), which previously threw.
- **Projection-only converters with `[MapUsing(..., ProjectUsing = nameof(M))]`.** `ProjectTo{Dest}`
  calls (or, with `InlineInProjection`, inlines) `M` instead of the converter, so untranslatable
  in-memory logic can have a SQL-friendly twin. A context-taking converter with one stays in the
  projection.
- **Polymorphic SQL projections.** A `[MapInclude]` mapping now gets a `ProjectTo{Dest}()` built
  from type tests (`source is Dog ? (AnimalDto)new DogDto { ... } : ...`), and other projections
  that reference it, as a nested property or a collection element, no longer lose their whole
  projection. Verified against SQLite for TPH and TPT hierarchies in a new
  `AnvilMap.ProjectionTranslationTests` project. AM028 now only reports a polymorphic projection
  that can't be built because a derived mapping can't be projected.
- **Conditions in projections with `[MapCondition(..., IncludeInProjection = true)]`.** The
  condition's body is inlined and the property projects as `(condition) ? value : fallback` (a SQL
  `CASE`), falling back to the `[MapDefault]` value or `default`. New warning AM037 reports
  conditions that can't be projected (they take the destination or context, or can't be inlined).
- **Configuration classes with `[MapBetween(typeof(Source), typeof(Destination))]`.** One mapping
  pair per class, for types that can't carry mapping attributes themselves. Companion attributes
  and converter/condition methods live on the class, and the generated methods are the same as
  for `[MapTo]`. New `[MapIgnoreProperty(typeof(Dest), nameof(Dest.Prop))]` ignores a
  destination property from the declaring type (it also works next to `[MapTo]`/`[MapFrom]`), with
  warning AM039 for a name the destination doesn't have.
- **Multi-project solutions.** Each project's mapping methods now live on its own public
  `AnvilMap.GeneratedMappings_{Assembly}` class, so several projects can declare mappings without
  their generated types colliding (CS0436 before). A nested or element property can use a
  mapping generated in a referenced project (left out of SQL projections, with new Info AM040).
  The dispatcher and `IMapper` in each project cover its own mappings and those of every project
  it references, including a project with no mappings of its own.
- **`services.AddAnvilMap()`**, emitted when the project references
  `Microsoft.Extensions.DependencyInjection.Abstractions`. It registers `AnvilMapService` as the
  singleton `IMapper` (`TryAdd`, so a second call or an existing registration wins).

### Changed (breaking)

- **`GeneratedMappings` and `AnvilMapService` are now `internal`**, and the `To{Dest}()`,
  `ProjectTo{Dest}()` and projection-field members moved to `GeneratedMappings_{Assembly}`.
  Extension-method calls, `GeneratedMappings.Map(...)`, `GeneratedMappings.{X}To{Y}Projection`
  and `new AnvilMapService()` keep compiling within the declaring project. What breaks: naming
  `AnvilMapService` from another project (use `IMapper` or `AddAnvilMap()` there), calling an
  extension method in static form (`GeneratedMappings.ToUserDto(user)`), and reflection on
  `AnvilMap.GeneratedMappings` for the `To{Dest}()` methods.

### Fixed

- A `private` or `protected` `[MapUsing]`/`[MapCondition]` method (or one on a private nested
  type) produced generated code that didn't compile. It's now reported as error AM038 and the
  property is skipped.
- A destination with no usable constructor and no init-only property was emitted as
  `new Dest()` and failed to compile (CS7036); it's now skipped with AM006 like other
  unconstructible destinations.
- A mutable destination built through a matched constructor no longer makes the dispatcher and
  interceptors reference a two-argument overload that was never generated (CS1501).
- A projection that left out a constructor argument (e.g. an enum converted to string, AM022)
  crashed the generator with a `KeyNotFoundException`; the argument now gets its type's default.

## [1.1.0] - 2026-09-01

### Added

- **Polymorphic mapping via `[MapInclude]`.** Map a base type to a base DTO so that a
  runtime-derived instance produces its correspondingly richer derived DTO (e.g. a `Dog` instance
  produces a `DogDto` carrying `Breed`, not a base `AnimalDto` missing it), instead of requiring a
  hand-written switch outside the generator.
- **Automatic enum conversions.** Enum-to-underlying-type and enum-to-`string()` conversions are
  now emitted inline without a hand-written `[MapUsing]` converter.
- **Broader destination collection support.** `ImmutableArray<T>` and `ObservableCollection<T>`
  destinations are now recognized alongside the existing `List<T>`/array/`IEnumerable<T>`/
  `HashSet<T>`-family support.
- **Inline `[MapUsing]` converters into SQL projections.** Opt in with
  `[MapUsing(nameof(Method), InlineInProjection = true)]` to splice a single-expression
  converter's body directly into `.ProjectTo{Dest}()`, instead of emitting a method call EF Core's
  translator can't see into.
- **AM001 now suggests the closest matching source property name** when a destination property
  looks like a typo (e.g. `FirstNam` vs `FirstName`), instead of only offering `[MapIgnore]` as a
  fix.
- 9 new diagnostics, AM022-AM030, covering the features above - see
  `src/AnvilMap.Generator/AnalyzerReleases.Shipped.md` for the full list.

### Fixed

- **AM018 false positive** breaking real builds for same-element-type collection mappings (e.g.
  `List<int>` to `HashSet<int>`), which never actually calls a nested mapping method.
- **Unrecognized destination collection types silently defaulted to `List<T>`.** For example,
  `Dictionary<string,int>` to `IReadOnlyDictionary<string,int>` produced a broken `.ToList()` call
  and a `CS0266` build error with no generator diagnostic pointing at the cause. Unsupported
  shapes now correctly fall through to the existing AM003 diagnostic instead.
- **Incremental generator caching.** `MappingDeclaration`/`ExplicitIncludeMapping` had a broken
  equality contract that could defeat the generator's own per-node incremental caching, causing
  unnecessary full regeneration on unrelated edits. Purely a generator-performance fix; generated
  output is unaffected.

## [1.0.0] - 2026-08-28

Initial public release, published as **AnvilMap**.

### Added

- Compile-time object-to-object mapping via `[MapTo]`/`[MapFrom]`, with no runtime reflection.
- `[MapProperty]`, `[MapCondition]`, `[MapUsing]`, `[MapDefault]`, and `[MapIgnore]`
  attribute-based customization.
- Naming-convention flattening (e.g. `source.Address.City` maps to `destination.AddressCity`).
- SQL-projection generation (`ProjectTo{Dest}()`) for EF Core-translatable queries, alongside
  imperative `To{Dest}()` mapping.
- Interceptor-based direct dispatch for `GeneratedMappings.Map<TSource,TDestination>(...)` call
  sites.
- Roslyn code fixes for common diagnostics.
- AM001-AM021 diagnostics.
