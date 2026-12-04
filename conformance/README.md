# COGS 2.0 conformance corpus

The Windows/Ubuntu CI matrix includes model-comparison qualification with externally
installed Typst and pypdf pinned in `tools.json`. `scripts/Install-Typst.ps1` verifies the
official compiler archive checksum before extraction. Set `COGS_TYPST` to its
absolute executable for the real-compiler unit test, then run:

```powershell
python scripts/test_model_comparison.py --cogs ../Cogs.Console/bin/Release/net10.0/cogs.dll `
  --typst $env:COGS_TYPST --output ../generated/comparison-report
```

The corpus retains a multi-page PDF, Markdown, editable Typst source and a
verification summary. It checks final-entry coverage, safe text, accessibility
tags, source hashes, and repeatable extracted content/page count. Markdown and
Typst compare byte-for-byte; PDF bytes do not. CI retains the report for visual
inspection. Comparison needs no external model checkout or proprietary code.

This directory is the checked-in, publisher-neutral COGS 2.0 conformance
corpus. `model` is a valid model that deliberately combines inheritance,
abstract types, multiple identification fields, recursive composites,
property-local item and composite subtype permissions (including exact item
references and assignable item references),
ordered collections, a finite cardinality far beyond machine integer ranges,
facets, ignored historical CSV metadata, and every runtime builtin.
`instances/full.json` and `instances/full.xml` are schema-valid semantic peers;
the JSON fixture additionally carries integer values beyond the decimal range
to exercise lossless arbitrary-precision JSON parsing. Temporal strings use
the standard annotation-only JSON Schema formats, while Gregorian partial dates
use PascalCase component objects in JSON and XSD lexical values in XML.

Run the local conformance gates after building the Release CLI:

```powershell
pwsh conformance/scripts/Test-Conformance.ps1 `
  -CogsDll Cogs.Console/bin/Release/net10.0/cogs.dll
```

After generating and building the C#, Python, and TypeScript packages below
`generated/conformance`, execute the same full instances through both language
orders and both wire formats with:

```powershell
pwsh conformance/scripts/Test-GeneratedRuntimes.ps1 `
  -CogsDll Cogs.Console/bin/Release/net10.0/cogs.dll
```

Generated TypeScript package verification deliberately avoids lifecycle
scripts and lockfiles. On POSIX, install and build with the package prefix and
dry-pack the package path:

```sh
npm --prefix ./generated/conformance/typescript install --ignore-scripts --no-package-lock
npm --prefix ./generated/conformance/typescript run build
npm pack ./generated/conformance/typescript --dry-run
```

With npm 10 on Windows, run `install` from inside the package because a
project-scoped `--prefix` may be ignored or treated as a package spec. The
prefixed build and path-based pack remain reliable:

```powershell
Push-Location .\generated\conformance\typescript
npm install --ignore-scripts --no-package-lock
Pop-Location
npm --prefix .\generated\conformance\typescript run build
npm pack .\generated\conformance\typescript --dry-run
```

The CI loop hash-guards each generated `package.json` before and after install.
An install that rewrites the generated manifest is a conformance failure.

The runtime probe checks every builtin lexical value, exact decimals and large
integers, an ordered repeated duration list with fractional, negative, and
year/month lexemes, recursive and substituted composites, a
signed-32-bit calendar-year boundary matrix, Gregorian component-object/XML
lexical conversion,
delimiter-adversarial four-field identity tuple, forward/repeated/external
references, definition state, and direct/path/stream APIs. Every JSON and XML
file emitted at each language boundary is passed back through
`validate-instance` before the next runtime consumes it. Interpreter discovery
honors `COGS_PYTHON` and `COGS_NODE` before portable command names.

The C# probe also serializes the full instance into RDF and checks ordered
collection sequence, multiplicity, empty lists, membership consistency,
primitive lexemes, and nested/inherited properties. RDF/JSON-LD is a first-class
serialization family, not a projection. The RDF publisher alone emits the
`<slug>.context.jsonld` instance context and the self-contained complete
`<slug>.ontology.jsonld` ontology. Publisher tests and the conformance utility
parse matching JSON-LD and Turtle graphs offline with dotNetRDF and require
strict graph equality. Contexts remain byte-repeatable, while both ontology
encodings are compared as the semantic RDF graph. OWLAPI
checks ontology parsing/profile membership, not RDF list instance validation.

## NuGet tool packaging gate

After the normal build, runtime and conformance gates, CI runs
`scripts/Test-ToolPackaging.ps1` on Windows and Ubuntu. It reproduces the old
failure mode (a versioned CLI followed by an unversioned `Cogs.Common` rebuild),
then proves isolated packaging remains independent of those shared outputs.
Both repeated builds and installed-tool checks use space-containing paths.
Malformed-package cases cover missing assemblies, assembly-version mismatches,
dependency versions/runtime paths, tool entry points and package versions.

For a local qualified package:

```powershell
pwsh conformance/scripts/New-ToolPackage.ps1 -PackageVersion 2.0.0 `
  -Configuration Release -WorkDirectory ([IO.Path]::GetTempPath()) `
  -PackageOutputDirectory (Join-Path ([IO.Path]::GetTempPath()) 'cogs-packages')
```

The script explicitly restores, builds and packs `Cogs.Console.csproj` and its
dependencies with one version and isolated artifacts path. It keeps tool identity
and symbol settings unchanged. `GeneratePackageOnBuild=false` applies only to
these commands, not the project default. Do not replace this with a late
`dotnet pack --no-build` over ordinary `bin`/`obj`: conformance probes may have
rebuilt dependencies with their default version.

`scripts/Verify-ToolPackage.ps1 -PackagePath <file.nupkg> -ExpectedVersion <version>`
inspects PE metadata without loading assemblies. All six COGS assembly versions
and internal references must match the expected release version; third-party
versions are independent. Package identity, tool entry point and `cogs.deps.json`
must agree. The exact package is then installed in a fresh tool directory from a
local-only feed with an isolated cache, and **only general `--help`** is invoked.
This is a packaging/startup gate, not another model or publisher conformance run.
It changes neither global tools nor user NuGet configuration. Failure logs remain
in the work directory and block package upload. CI uploads the explicit newly
qualified path, not a wildcard that could select stale packages.

The existing commit-count release process supplies new versions. No script
publishes, overwrites or unlists NuGet releases; `2.0.790` remains unsuitable for
installation.

## Primary SHACL output

`publish-rdf` emits `<slug>.shacl.ttl` as a primary closed RDF instance-shape
output alongside the OWL ontology, ontology JSON-LD and instance context.
SHACL has the same primary-output status as JSON Schema and XML Schema.
`publish-owl` remains a hidden compatible CLI alias; the library is `RdfPublisher`.

The same transaction emits `<slug>.shacl12.ttl`, a native SHACL 1.2 draft
alternative under `<termBase>shapes/1.2/`. Keep the existing `.shacl.ttl` for
production validation. Do not merge them. Their spec versions are pinned in
`tools.json`; `SHC2002` explains experimental engine qualification.

`rdf/model` and `rdf/test_shacl.py` exercise the stable SHACL Core/SPARQL profile
with pySHACL and the independent Apache Jena gate in `java-shacl`. Versions are
pinned in `tools.json`. Tests cover closed inheritance, exact/subtype rules,
ancestor assertions, external placeholders, compound keys, primitives/facets,
shared and recursive composites, and ordered occurrences versus unordered sets.
Ordered cases include optional omission and explicit emptiness, required
absence/underflow, populated membership without a list, duplicates, reference
members, and finite/unbounded/arbitrary-size occurrence bounds. Generated C#
omits only empty optional companions and retains existing graph conflict checks.
Containment cases include inherited and abstract owners, exact/subtype routes,
zero-maximum edges, unrelated roots, acyclic owners of recursive types, and
disconnected recursive islands. Every corpus case also runs against test-only
former global containment queries in both engines to require identical overall
conformance. Validation timings are reported without a timing threshold.
Every corpus case also compares parameterized components with test-only inline
equivalents. Isolated positive/negative probes exercise every emitted component,
including zero values, optional maxima, exact lexemes, and huge bounds. Test
fixtures use N-Triples (a Turtle subset) to avoid host numeric reformatting.
Validation uses data alone, without inference or ontology merging. The corpus
also requires JSON-LD instance graph equality and meta-SHACL validity. The
informational `SHC2001` describes native-interchange checks that cannot be
uniformly implemented in portable SHACL. All `.ttl` files receive semantic
regeneration comparison; only ontology Turtle receives OWLAPI profile checking.

After installing the manifest's pySHACL version and building the Java 21
validator with `mvn -f conformance/java-shacl/pom.xml package`, run the shared
gate with the selected Python interpreter:

```powershell
dotnet Cogs.Console/bin/Release/net10.0/cogs.dll publish-rdf `
  conformance/rdf/model generated/shacl-conformance/rdf --overwrite
& $env:COGS_PYTHON conformance/rdf/test_shacl.py `
  generated/shacl-conformance/rdf/rdf_conformance.shacl.ttl `
  generated/shacl-conformance/cases `
  --jena-jar conformance/java-shacl/target/shacl-validator.jar
```

The workflow additionally supplies executed generated C# RDF and matching
shapes through `--instance` and `--instance-shapes`, then validates its equivalent
JSON-LD graph with both engines. Larger count bounds use SPARQL rather than
overflowing Jena's Int32 Core count implementation. The manifest separately
records Jena's large duration-component reporting limitation.

`rdf/test_shacl12.py <native-shapes> <report-directory> --jena-jar <jar>`
records the native corpus and isolated feature probes in both current engines.
Each engine has a three-minute budget. JSON reports and capability summaries
are uploaded by CI. Accepted negatives, ignored constraints, rejected syntax,
errors, and timeouts remain visible and nonblocking, not evidence of native
conformance. Artifact generation, Turtle parsing, structural assertions, and
semantic repeatability still gate both profiles. Enabling native release
validation is a future explicit change after the specification is official and
every emitted feature is supported by both engines.

Generated XML writers mark every top-level and property item reference with
the unqualified `isReference="true"` attribute. The runtime probe verifies the
marker inventory, legacy unmarked input, the equivalent `isReference="1"`
lexeme, and rejection of false, qualified, unknown, or full-item markers. The
XSD structure tests separately verify that every reference type reuses the
ordered global `IdentificationGroup`.

Each generated runtime also runs the same compact negative matrix for duplicate
raw JSON fields and full definitions, missing and empty string/URI identity
components, unknown JSON/XML content and XML attributes, malformed primitives,
abstract or incompatible discriminators, forbidden composite substitution,
XML DTDs, mixed text, namespace and element-order violations, and unqualified
`xsi:type` QNames, including invalid `isReference` placement and values.

The negative cases are declared in `invalid/manifest.json`. Each case copies
the valid model to a fresh temporary directory, applies exactly one mutation,
and requires both CLI exit code `100` and the listed stable diagnostic code.
This keeps every invalid fixture one-purpose without duplicating an entire
model tree.

`tools.json` pins external conformance-tool versions used by CI, including the
LinkML CLI and `linkml-runtime` as separate versions so dependency resolution
cannot silently change generated-code behavior. The secondary gate uses OWLAPI
to parse the generated W3C Turtle and check the OWL 2 DL profile, a checked-in
semantic DCTAP profile validator, and a checked-in semantic UML/XMI
structure/reference validator. The sample, main conformance, starter, and
`rdf/model` stress ontologies all receive mandatory profile checks. The stress
fixture covers separate finite object/data restrictions, huge exact/bounded
cardinalities, and every unsupported temporal/Gregorian enumeration. `OWL2008`
warns that only those OWL enumerations are omitted; the SHACL corpus and JSON/XML
tests still check their allowed and disallowed values.

`Cogs.Conformance.RdfGraphComparer --verify-ontologies` verifies matching
Turtle/JSON-LD graphs and all six cardinality predicates by full IRI. It rejects
combined restrictions, malformed/noncanonical integers and incompatible
property/range qualifiers using `BigInteger`, not a formatting-dependent
scanner. Publisher tests compare exact expected values, including 27-digit
bounds, in both encodings. OWLAPI's Java object model uses `int` cardinalities:
its self-test proves small bounds survive as both logical axioms across parsing
and serialization, but no lossless OWLAPI round trip is claimed above Int32.
Its scanner is only a diagnostic hint; graph-level verification is mandatory.
Both large bounds and zero/exact/unbounded behavior retain the COGS contract.
Stress artifacts participate in regeneration and encoding-equality gates.
Negative mutations prove that dangling DCTAP shapes
and XMI classifier references are rejected. These checks do not imply OWL reasoning,
independent DCTAP certification, official OMG XMI schema validation, or
headless Eclipse UML2 loading. Tools that are not available as reproducibly
pinned portable dependencies are listed explicitly so CI cannot accidentally
imply that they were exercised.
Java JAXP/Xerces is not used as the authoritative XSD gate: its schema grammar
rejects standards-valid, arbitrary-size `maxOccurs` values. The COGS instance
validator combines generated-XSD validation with exact COGS lexical and
cardinality checks. The processor limitation is recorded in `tools.json`.

Graphviz 16.1 or later is required for rendering, with no exact-version pin.
CI tries apt/Chocolatey first and uses checksum-verified official fallbacks
only for older installs. Ubuntu fallback packages must match the runner release.
The verified `.deb` is extracted into a fresh private tool directory rather
than installed over Ubuntu's split Graphviz packages. Apt installs only the
supporting GTK runtime at this stage. `COGS_DOT` points to a launcher that sets
private library/plugin paths for its child process; plugin configuration runs
without sudo and writes only the private cache. System Graphviz files and the
workflow's global library environment remain unchanged.
The private cache prefers GD JPEG encoding with Cairo drawing for `jpeg`,
`jpg`, and `jpe`, avoiding Ubuntu 26.04's empty-output GDK/Glycin JPEG behavior.
Only JPEG device priorities change; image loaders, other output formats and
explicit renderer choices are retained. Apt provides `libgd3` as a supporting
runtime. All four smoke checks still require nonempty successful output.
`Test-GraphvizInstallation.ps1` checks minimum/newer versions, fallback selection,
checksum rejection, unsupported platforms/releases, extraction failures and
private-cache isolation without installing tools. On Linux it also executes the
launcher to check quoting, argument/exit-code forwarding and environment scope.
Cache-preference tests cover all JPEG aliases, unrelated entries, unavailable
GD encoders, priority conflicts and idempotent configuration.
Regeneration comparisons apply within the same renderer version/environment.

Graphviz emits a standard SVG 1.1 document that may include its standard
DOCTYPE. The secondary-artifact validator permits that declaration only for
SVG parsing and disables external entity resolution. This is not an exception
to the generated COGS XML instance contract: the instance runtimes and
validator continue to reject every DTD.

The regeneration gate requires the same relative artifact inventory on both
runs. It compares every artifact other than ``.ttl`` and ``.ontology.jsonld``
byte-for-byte, including ``.context.jsonld``. Both ontology encodings are parsed
with dotNetRDF and compared by strict RDF graph isomorphism.
The comparer checks ground triples exactly, partitions anonymous-node triples
into blank-node-connected components, and matches those components with
``Graph.Equals``. This avoids pathological whole-graph searches on large
ontologies without weakening equality. Blank-node labels, prefix aliases,
triple order, and formatting remain serialization details. Changed IRIs,
literals, datatypes, language tags, or blank-node subgraphs still fail the gate.
OWL restrictions are emitted as anonymous inline ``rdfs:subClassOf`` values so
the Turtle remains readable next to its owning class.

The comparer is part of the solution and can also be exercised directly:

```powershell
dotnet run --project conformance/dotnet/Cogs.Conformance.RdfGraphComparer -- --self-test
dotnet run --project conformance/dotnet/Cogs.Conformance.RdfGraphComparer -- .\expected-tree .\actual-tree
dotnet run --project conformance/dotnet/Cogs.Conformance.RdfGraphComparer -- --verify-ontologies .\generated
```

The cross-encoding check requires a matching Turtle file for every ontology
JSON-LD file and rejects changed triples, malformed input, remote contexts,
and named graphs. Its self-test also covers missing/extra file inventories.

Byte repeatability for the remaining secondary artifacts also depends on two
cross-platform rules: Sphinx-safe document names are lowercased invariantly,
and variable Graphviz PDF timestamps are replaced without changing the metadata
field width. The second-generation tree comparison exercises both rules.

The downstream probe script checks the exact pinned SDTL and DDI Lifecycle
commits. Its snapshots contain diagnostic code sets rather than prose so a
wording change does not create noise while any model-contract drift still
fails CI.

The complete checked-in suite has passed equivalent baseline executions on
Windows (Python 3.11.9, Node 22.23.1/npm 10.9.8) and an isolated read-only
source copy on Debian 12 (Python 3.11.14, Node 22.22/npm 10.9.4). The Debian
run is Linux evidence, not Ubuntu Noble evidence. A hosted GitHub Actions run
on the configured Windows/Ubuntu matrix remains an operational release
qualification and must not be inferred from these local baselines.
