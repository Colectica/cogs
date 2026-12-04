using Cogs.Model;
using Cogs.Publishers;
using Cogs.Publishers.Csharp;
using Cogs.SimpleTypes;
using __CogsGeneratedNamespace;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using VDS.RDF;
using Xunit;

namespace Cogs.Tests;

public sealed class CSharpPublisherTests
{

    [Fact]
    public void FrameworkBindingUsesSeparateXmlAndRdfNamespaces()
    {
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(BuildRdfNullCheckModel(), target)
            {
                WriteCsproj = true,
                IncludeNetFramework472 = true,
                XmlNamespace = "ddi:instance:4_0",
                TargetNamespace = "https://example.org/vocabulary#",
            }.Publish();

            XDocument project = XDocument.Load(Path.Combine(target, "Test.Generated.csproj"));
            Assert.Equal("net472;net10.0", project.Descendants("TargetFrameworks").Single().Value);
            Assert.Contains("ddi:instance:4_0", File.ReadAllText(Path.Combine(target, "DependantTypes.cs")));
            Assert.Contains("https://example.org/vocabulary#", File.ReadAllText(Path.Combine(target, "ItemContainer.Xml.cs")));
        });
    }
    [Fact]
    public void OrderedRdfHelperPreservesDuplicatesEmptyListsAndRejectsConflictingGraphs()
    {
        const string member = "urn:member", companion = "urn:memberList";
        var graph = new Graph();
        INode subject = graph.CreateUriNode(UriFactory.Create("urn:subject"));
        INode a = graph.CreateLiteralNode("a"), b = graph.CreateLiteralNode("b");
        CogsRdfCodec.WriteOrderedProperty(graph, subject, member, companion, [a, b, a], required: false);
        INode head = Assert.Single(graph.GetTriplesWithSubjectPredicate(subject,
            graph.CreateUriNode(UriFactory.Create(companion)))).Object;
        Assert.Equal(new[] { a, b, a }, graph.GetListItems(head));
        Assert.Equal(2, graph.GetTriplesWithSubjectPredicate(subject, graph.CreateUriNode(UriFactory.Create(member))).Count());
        int triples = graph.Triples.Count;
        CogsRdfCodec.WriteOrderedProperty(graph, subject, member, companion, [a, b, a], required: false);
        Assert.Equal(triples, graph.Triples.Count);
        Assert.Throws<InvalidOperationException>(() => CogsRdfCodec.WriteOrderedProperty(graph, subject, member, companion, [b, a], required: false));
        Assert.Throws<InvalidOperationException>(() => CogsRdfCodec.WriteOrderedProperty(graph, subject, member, companion, [], required: false));
        Assert.Equal(triples, graph.Triples.Count);

        CogsRdfCodec.WriteOrderedProperty(graph, subject, "urn:empty", "urn:emptyList", [], required: false);
        Assert.Equal(triples, graph.Triples.Count);
        CogsRdfCodec.WriteOrderedProperty(graph, subject, "urn:empty", "urn:emptyList", [], required: true);
        Assert.Equal(graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RDF + "nil")), Assert.Single(
            graph.GetTriplesWithSubjectPredicate(subject, graph.CreateUriNode(UriFactory.Create("urn:emptyList")))).Object);
        // Existing explicit emptiness remains valid and is not deleted.
        CogsRdfCodec.WriteOrderedProperty(graph, subject, "urn:empty", "urn:emptyList", [], required: false);
        Assert.Equal(triples + 1, graph.Triples.Count);

        graph.Assert(subject, graph.CreateUriNode(UriFactory.Create("urn:orphanMember")), a);
        Assert.Throws<InvalidOperationException>(() => CogsRdfCodec.WriteOrderedProperty(
            graph, subject, "urn:orphanMember", "urn:orphanMemberList", [], required: false));
        Assert.Equal(triples + 2, graph.Triples.Count);
    }

    [Theory]
    [InlineData("multiple")]
    [InlineData("cycle")]
    [InlineData("missing-rest")]
    [InlineData("multiple-first")]
    [InlineData("literal-rest")]
    [InlineData("bad-nil")]
    [InlineData("extra-membership")]
    public void OrderedRdfHelperRejectsMalformedExistingCollections(string mutation)
    {
        var graph = new Graph();
        INode subject = graph.CreateUriNode(UriFactory.Create("urn:subject"));
        IUriNode companion = graph.CreateUriNode(UriFactory.Create("urn:valuesList"));
        IUriNode first = graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RDF + "first"));
        IUriNode rest = graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RDF + "rest"));
        INode value = graph.CreateLiteralNode("value");
        INode head = graph.AssertList([value]);
        graph.Assert(new Triple(subject, companion, head));
        if (mutation == "multiple") graph.Assert(new Triple(subject, companion, graph.CreateBlankNode()));
        if (mutation is "cycle" or "missing-rest" or "literal-rest")
        {
            graph.Retract(graph.GetTriplesWithSubjectPredicate(head, rest).ToArray());
            if (mutation != "missing-rest") graph.Assert(new Triple(head, rest, mutation == "cycle" ? head : value));
        }
        if (mutation == "multiple-first") graph.Assert(new Triple(head, first, graph.CreateLiteralNode("extra")));
        if (mutation == "bad-nil") graph.Assert(new Triple(graph.CreateUriNode(UriFactory.Create(NamespaceMapper.RDF + "nil")), first, value));
        if (mutation == "extra-membership") graph.Assert(new Triple(subject,
            graph.CreateUriNode(UriFactory.Create("urn:values")), graph.CreateLiteralNode("extra")));
        int triples = graph.Triples.Count;
        Assert.Throws<InvalidOperationException>(() => CogsRdfCodec.WriteOrderedProperty(
            graph, subject, "urn:values", "urn:valuesList", [value], required: false));
        Assert.Throws<InvalidOperationException>(() => CogsRdfCodec.WriteOrderedProperty(
            graph, subject, "urn:values", "urn:valuesList", [], required: false));
        Assert.Equal(triples, graph.Triples.Count);
    }

    [Fact]
    public void GeneratedOrderedRdfPackageCompilesAndPreservesAllValueKindsAndInheritance()
    {
        WithTemporaryDirectory(parent =>
        {
            CogsModel model = BuildRdfNullCheckModel(ordered: true);
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(model, target) { IsNullableEnabled = true, WriteCsproj = true }.Publish();
            Assert.Empty(Directory.EnumerateFiles(target, "*.context.jsonld"));
            string projectPath = Path.Combine(target, "Test.Generated.csproj");
            XDocument project = XDocument.Load(projectPath);
            project.Root.Element("PropertyGroup").Add(new XElement("OutputType", "Exe"));
            project.Save(projectPath);
            string cases = string.Join("," + Environment.NewLine, RdfValueTypes.Select(x => (x.CogsType, x.Suffix))
                .Concat(RdfReferencePrimitives).Select(x => $"({JsonSerializer.Serialize(x.Suffix)}, {JsonSerializer.Serialize(x.CogsType)})"));
            File.WriteAllText(Path.Combine(target, "Program.cs"), OrderedRdfProbe.Replace("__CASES__", cases, StringComparison.Ordinal));
            RunDotNet(target, "build", projectPath, "--configuration", "Release", "--verbosity", "minimal", "-p:WarningsAsErrors=CS0472");
            RunDotNet(target, Path.Combine(target, "bin", "Release", "net10.0", "Test.Generated.dll"));
        });
    }

    private static readonly (string CogsType, string ClrType, string Suffix)[] RdfValueTypes =
    {
        ("boolean", "bool", "Boolean"),
        ("float", "float", "Float"),
        ("double", "double", "Double"),
        ("int", "int", "Int"),
        ("long", "long", "Long"),
        ("unsignedLong", "ulong", "UnsignedLong"),
        ("nonPositiveInteger", "long", "NonPositiveInteger"),
        ("negativeInteger", "long", "NegativeInteger"),
        ("nonNegativeInteger", "long", "NonNegativeInteger"),
        ("positiveInteger", "long", "PositiveInteger"),
        ("decimal", "decimal", "Decimal"),
        ("duration", "TimeSpan", "Duration"),
        ("dateTime", "DateTimeOffset", "DateTime"),
        ("date", "DateOnly", "Date"),
        ("time", "TimeOnly", "Time"),
    };

    private static readonly (string CogsType, string Suffix)[] RdfReferencePrimitives =
    {
        ("string", "String"), ("anyURI", "Uri"), ("language", "Language"), ("gYear", "Year"), ("gYearMonth", "YearMonth"),
        ("gMonthDay", "MonthDay"), ("gDay", "Day"), ("gMonth", "Month"),
        ("langString", "LangString"), ("cogsDate", "CogsDate"),
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RdfNullChecksMatchGeneratedClrTypes(bool nullableEnabled)
    {
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(BuildRdfNullCheckModel(), target)
            {
                IsNullableEnabled = nullableEnabled,
            }.Publish();

            string source = File.ReadAllText(Path.Combine(target, "ValueObject.cs"));
            string rdf = source[source.IndexOf("public virtual INode AddTriples", StringComparison.Ordinal)..];
            foreach (var (_, clrType, suffix) in RdfValueTypes)
            {
                Assert.Contains($"public {clrType} Required{suffix}", source);
                Assert.Contains($"public {clrType}? Optional{suffix}", source);
                Assert.Contains($"public List<{clrType}> {suffix}Values", source);
                Assert.DoesNotContain($"if (Required{suffix} != null)", rdf);
                Assert.Contains($"if (Optional{suffix} != null)", rdf);
                Assert.Matches($@"foreach \(var obj in {suffix}Values\)\s*\{{\s*graph.Assert", rdf);
            }
            foreach (var (_, suffix) in RdfReferencePrimitives)
            {
                Assert.Contains($"if (Required{suffix} != null)", rdf);
                Assert.Contains($"if (Optional{suffix} != null)", rdf);
                Assert.Matches($@"foreach \(var obj in {suffix}Values\)\s*\{{\s*if \(obj != null\)", rdf);
            }
            Assert.Contains("if (NestedValue != null)", rdf);
            Assert.Contains("if (RelatedItem != null)", rdf);
            foreach (string name in new[] { "NestedValues", "RelatedItems" })
                Assert.Matches($@"foreach \(var referencedItem in {name}\)\s*\{{\s*if \(referencedItem != null\)", rdf);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GeneratedRdfPackageCompilesWithoutValueNullWarningsAndPreservesTriples(bool nullableEnabled)
    {
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(BuildRdfNullCheckModel(), target)
            {
                IsNullableEnabled = nullableEnabled,
                WriteCsproj = true,
            }.Publish();
            string projectPath = Path.Combine(target, "Test.Generated.csproj");
            XDocument project = XDocument.Load(projectPath);
            project.Root.Element("PropertyGroup").Add(new XElement("OutputType", "Exe"));
            project.Save(projectPath);
            string cases = string.Join("," + Environment.NewLine, RdfValueTypes.Select(x =>
                $"    ({JsonSerializer.Serialize(x.Suffix)}, {JsonSerializer.Serialize(x.CogsType)})"));
            File.WriteAllText(Path.Combine(target, "Program.cs"),
                RdfNullCheckProbe.Replace("__CASES__", cases, StringComparison.Ordinal), new UTF8Encoding(false));

            RunDotNet(target, "build", projectPath, "--configuration", "Release",
                "--verbosity", "minimal", "-p:WarningsAsErrors=CS0472");
            RunDotNet(target, Path.Combine(target, "bin", "Release", "net10.0", "Test.Generated.dll"));
        });
    }

    [Fact]
    public void PublishEmitsNet10StrictSystemTextJsonPackageAndLosslessMappings()
    {
        CogsModel model = BuildModel();
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(model, target)
            {
                WriteCsproj = true,
                IsNullableEnabled = true,
            }.Publish();

            XDocument project = XDocument.Load(Path.Combine(target, "Test.Generated.csproj"));
            Assert.Equal("net10.0", project.Descendants("TargetFramework").Single().Value);
            Assert.Equal("test_model", project.Descendants("PackageId").Single().Value);
            Assert.Equal("2.3.4-rc.1", project.Descendants("Version").Single().Value);
            Assert.DoesNotContain(project.Descendants("PackageReference"), x =>
                x.Attribute("Include")?.Value.Contains("Newtonsoft", StringComparison.OrdinalIgnoreCase) == true);

            string runtime = File.ReadAllText(Path.Combine(target, "DependantTypes.cs"));
            Assert.Contains("using System.Text.Json;", runtime);
            Assert.Contains("JsonConverter<ItemContainer>", runtime);
            Assert.Contains("Utf8JsonReader", runtime);
            Assert.Contains("Utf8JsonWriter", runtime);
            Assert.Contains("WriteRawValue", runtime);
            Assert.Contains("HashSet<CogsIdentityKey>", runtime);
            Assert.Contains("Duplicate JSON field", runtime);
            Assert.Contains("var definitions = new List<(JsonElement Json, IIdentifiable Item)>", runtime);
            Assert.Contains("return true;", runtime);
            Assert.Contains("LoadJson(Stream stream)", runtime);
            Assert.Contains("DumpJson(Stream stream", runtime);
            Assert.Contains("LoadXml(Stream stream)", runtime);
            Assert.Contains("DumpXml(Stream stream", runtime);
            Assert.Contains("LoadXmlAsync(Stream stream", runtime);
            Assert.Contains("DumpXmlAsync(Stream stream", runtime);
            Assert.Contains("DtdProcessing = DtdProcessing.Prohibit", runtime);
            Assert.Contains("EnsurePrimitiveContent(typeElement, langString: false)", runtime);
            Assert.Contains("AddNamespaceDeclarations(element)", runtime);
            Assert.Contains("element.SetAttributeValue(\"isReference\", \"true\")", runtime);
            Assert.Contains("allowReferenceMarker: true", runtime);
            Assert.Contains("attribute.Name == XName.Get(\"isReference\")", runtime);
            Assert.Contains("attribute.Value is not (\"true\" or \"1\")", runtime);
            Assert.Contains("ReadCanonicalJsonInteger", runtime);
            Assert.Contains("CogsUriReference.IsValid", runtime);
            Assert.Contains("\"gYear\" => ReadGYear(element)", runtime);
            Assert.Contains("EnsureFields(element, \"gYearMonth\", [\"Year\", \"Month\"], [\"Timezone\"])", runtime);
            Assert.Contains("writer.WriteNumber(\"Year\", value.Year)", runtime);
            Assert.Contains("case CogsDateType.GYearMonth: WriteGYearMonth", runtime);
            Assert.Contains("internal static ILiteralNode CreateRdfLiteral", runtime);
            Assert.Contains("CogsDateType.GYearMonth => NamespaceMapper.XMLSCHEMA + \"gYearMonth\"", runtime);
            Assert.Contains("public const string CogsVersion = \"2.0\"", runtime);
            Assert.Contains("https://example.org/test#instance/", runtime);
            Assert.Contains("Uri.EscapeDataString(identifiable.ReferenceId)", runtime);
            Assert.DoesNotContain("Newtonsoft", runtime, StringComparison.OrdinalIgnoreCase);

            string value = File.ReadAllText(Path.Combine(target, "ValueObject.cs"));
            Assert.Contains("public decimal? ExactDecimal", value);
            Assert.Contains("public long? ArbitraryInteger", value);
            Assert.Contains("public TimeSpan? FullDuration", value);
            Assert.Contains("public DateTimeOffset? Moment", value);
            Assert.Contains("public bool? Enabled", value);
            Assert.Contains("public int? Count", value);
            Assert.Contains("Pattern = \"[A-Z]{2}\\\\.[0-9]{2}\"", value);
            Assert.Contains("MinInclusive = \"-12345678901234567890.123\"", value);

            string item = File.ReadAllText(Path.Combine(target, "BaseItem.cs"));
            Assert.Contains("https://example.org/test#BaseItem", item);
            Assert.Contains("https://example.org/test#displayName", item);
            Assert.Contains("https://example.org/test#id", item);
            Assert.Contains("https://example.org/test#agencyUri", item);
            Assert.Contains("CogsPrimitiveCodec.CreateRdfLiteral(graph, DisplayName, \"string\")", item);
            Assert.DoesNotContain("test:DisplayName", item);

            string container = File.ReadAllText(Path.Combine(target, "ItemContainer.Xml.cs"));
            Assert.Contains("https://example.org/test#", container);
        });
    }

    [Fact]
    public void DirectGeneratedXmlWritersDelegateToTheMarkerAwareCodec()
    {
        CogsModel model = BuildModel(dto =>
        {
            var derived = dto.ItemTypes.Single(x => x.Name == "DerivedItem");
            derived.Properties.Add(DtoProperty("Parent", "DerivedItem"));
            derived.Properties.Add(DtoProperty("Children", "DerivedItem", maximum: "n"));
        });

        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(model, target).Publish();

            string item = File.ReadAllText(Path.Combine(target, "DerivedItem.cs"));
            Assert.Contains("return CogsXmlCodec.WriteStandalone(this, \"DerivedItem\")", item);
            Assert.DoesNotContain("public bool IsReference", item, StringComparison.Ordinal);
            string runtime = File.ReadAllText(Path.Combine(target, "DependantTypes.cs"));
            Assert.Contains("element.SetAttributeValue(\"isReference\", \"true\")", runtime);
        });
    }

    [Fact]
    public void OptionalValueTypesRemainNullableWhenNullableAnnotationsAreDisabled()
    {
        CogsModel model = BuildModel();
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(model, target) { IsNullableEnabled = false }.Publish();

            string value = File.ReadAllText(Path.Combine(target, "ValueObject.cs"));
            Assert.Contains("public bool? Enabled", value);
            Assert.Contains("public int? Count", value);
        });
    }

    [Fact]
    public void PublishPreservesExplicitXmlNamespaceAndPrefixOverrides()
    {
        CogsModel model = BuildModel();
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(model, target)
            {
                TargetNamespace = "https://example.org/overridden",
                TargetNamespacePrefix = "xsi",
            }.Publish();

            string runtime = File.ReadAllText(Path.Combine(target, "DependantTypes.cs"));
            Assert.Contains("public static string XmlNamespace { get; } = \"https://example.org/overridden\"", runtime);
            Assert.Contains("public static string XmlNamespacePrefix { get; } = \"xsi\"", runtime);
            Assert.Contains("? \"cogs\"", runtime);

            string item = File.ReadAllText(Path.Combine(target, "BaseItem.cs"));
            Assert.Contains("https://example.org/overridden#BaseItem", item);
            Assert.Contains("https://example.org/overridden#displayName", item);
            string container = File.ReadAllText(Path.Combine(target, "ItemContainer.Xml.cs"));
            Assert.Contains("https://example.org/overridden#", container);
        });
    }

    [Fact]
    public void PublishRejectsInvalidTargetNamespaceOptionsBeforeCommittingOutput()
    {
        CogsModel model = BuildModel();
        WithTemporaryDirectory(parent =>
        {
            string badPrefixTarget = Path.Combine(parent, "bad-prefix");
            Assert.Throws<InvalidOperationException>(() => new CSharpPublisher(model, badPrefixTarget)
            {
                TargetNamespacePrefix = "bad prefix",
            }.Publish());
            Assert.False(Directory.Exists(badPrefixTarget));
        });

        CogsModel badCSharpNamespace = BuildModel(dto =>
            dto.Settings.Single(setting => setting.Key == "CSharpNamespace").Value = "invalid namespace");
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "bad-csharp-namespace");
            Assert.Throws<InvalidOperationException>(() => new CSharpPublisher(badCSharpNamespace, target).Publish());
            Assert.False(Directory.Exists(target));
        });
    }

    [Fact]
    public void PublishDoesNotMutateModelAndIsByteDeterministic()
    {
        CogsModel model = BuildModel();
        string[] before = model.ItemTypes.Concat(model.ReusableDataTypes)
            .SelectMany(x => x.Properties).Select(x => x.DataTypeName).ToArray();

        WithTemporaryDirectory(parent =>
        {
            string first = Path.Combine(parent, "first");
            string second = Path.Combine(parent, "second");
            new CSharpPublisher(model, first) { WriteCsproj = true, IsNullableEnabled = true }.Publish();
            new CSharpPublisher(model, second) { WriteCsproj = true, IsNullableEnabled = true }.Publish();

            Assert.Equal(before, model.ItemTypes.Concat(model.ReusableDataTypes)
                .SelectMany(x => x.Properties).Select(x => x.DataTypeName));
            string[] files = Directory.GetFiles(first).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()!;
            Assert.Equal(files, Directory.GetFiles(second).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal));
            foreach (string file in files)
                Assert.Equal(File.ReadAllBytes(Path.Combine(first, file)), File.ReadAllBytes(Path.Combine(second, file)));
        });
    }

    [Fact]
    public void PublishPreservesWireNamesWhileNormalizingCSharpIdentifiersAndCompoundIds()
    {
        CogsModel model = BuildModel(hyphenatedNames: true);
        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            new CSharpPublisher(model, target) { IsNullableEnabled = true }.Publish();

            string item = File.ReadAllText(Path.Combine(target, "BaseItem.cs"));
            Assert.Contains("public abstract partial class BaseItem", item);
            Assert.Contains("[CogsType(\"Base-Item\"", item);
            Assert.Contains("[CogsProperty(\"Display-Name\"", item);
            Assert.Contains("public string? DisplayName", item);
            Assert.Contains("https://example.org/test#displayName", item);

            string identity = File.ReadAllText(Path.Combine(target, "IIdentifiable.Properties.cs"));
            Assert.Contains("string ID", identity);
            Assert.Contains("string AgencyURI", identity);
            string runtime = File.ReadAllText(Path.Combine(target, "DependantTypes.cs"));
            Assert.Contains("internal readonly struct CogsIdentityKey", runtime);
            Assert.Contains("Values.SequenceEqual(other.Values, StringComparer.Ordinal)", runtime);
            Assert.DoesNotContain("string.Join(\"|\"", runtime);
        });
    }

    [Fact]
    public void PublishRejectsGeneratedRuntimeAndMemberCollisions()
    {
        CogsModel runtimeCollision = BuildModel(dto => dto.ItemTypes[1].Name = "CogsIdentity");
        WithTemporaryDirectory(parent => Assert.Throws<InvalidOperationException>(() =>
            new CSharpPublisher(runtimeCollision, Path.Combine(parent, "output")).Publish()));

        CogsModel memberCollision = BuildModel(dto =>
            dto.ItemTypes[0].Properties.Add(DtoProperty("ReferenceId", "string")));
        WithTemporaryDirectory(parent => Assert.Throws<InvalidOperationException>(() =>
            new CSharpPublisher(memberCollision, Path.Combine(parent, "output")).Publish()));
    }

    [Fact]
    public void PublishRejectsRdfPropertyNameCollisionsWithoutReplacingExistingOutput()
    {
        CogsModel collision = BuildModel(dto =>
        {
            dto.ItemTypes[0].Properties.Add(DtoProperty("URLValue", "string"));
            dto.ReusableDataTypes[0].Properties.Add(DtoProperty("UrlValue", "string"));
        });

        WithTemporaryDirectory(parent =>
        {
            string target = Path.Combine(parent, "output");
            Directory.CreateDirectory(target);
            string sentinel = Path.Combine(target, "sentinel.txt");
            File.WriteAllText(sentinel, "preserve");

            CogsPublicationException exception = Assert.Throws<CogsPublicationException>(() =>
                new CSharpPublisher(collision, target) { Overwrite = true }.Publish());

            Assert.Contains("CSH1001", exception.Message);
            Assert.Equal("preserve", File.ReadAllText(sentinel));
            Assert.Single(Directory.GetFiles(target));
        });
    }

    [Theory]
    [InlineData("PT0.0000001S")]
    [InlineData("PT0.00000001S")]
    [InlineData("P1Y")]
    public void NativeDurationNeverSilentlyTruncates(string lexical)
    {
        Assert.Throws<FormatException>(() => Cogs.Common.CogsScalarValues.Duration(lexical));
    }

    [Fact]
    public void StructuredHelpersRetainPartialGregorianInformation()
    {
        Assert.Throws<FormatException>(() => new GMonthDay(2, 30));
        Assert.Throws<FormatException>(() => new LangString("not_a_language", "value"));
        Assert.Equal(int.MaxValue, new GYear("2147483647").Year);
        Assert.Equal(int.MinValue, new GYear("-2147483648").Year);
        Assert.Equal("-2147483648", new GYear(int.MinValue).LexicalValue);
        Assert.Equal(int.MinValue, new GYearMonth(int.MinValue, 12, "Z").Year);
        Assert.Throws<FormatException>(() => new GYear("2147483648"));
        Assert.Throws<FormatException>(() => new GYear("-2147483649"));
        Assert.Throws<FormatException>(() => new GYear("0000"));
        Assert.Throws<FormatException>(() => new GYearMonth("2147483648-01"));
    }

    [Theory]
    [InlineData("1970", CogsDateType.GYear)]
    [InlineData("\t1970-05:00\r\n", CogsDateType.GYear)]
    [InlineData("-2147483648", CogsDateType.GYear)]
    [InlineData("1970-05", CogsDateType.GYearMonth)]
    [InlineData("-0001-05-03:30", CogsDateType.GYearMonth)]
    [InlineData("1970-05-01", CogsDateType.Date)]
    [InlineData("1970-05-01T00:00:00Z", CogsDateType.DateTime)]
    [InlineData("P1D", CogsDateType.Duration)]
    [InlineData("-PT1H", CogsDateType.Duration)]
    public void ValidCogsDateXmlReadsWithoutFormatExceptions(string lexical, CogsDateType expectedType)
    {
        int threadId = Environment.CurrentManagedThreadId;
        int formatExceptions = 0;
        void CountExceptions(object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs args)
        {
            if (Environment.CurrentManagedThreadId == threadId && args.Exception is FormatException)
            {
                formatExceptions++;
            }
        }

        CogsDate date;
        AppDomain.CurrentDomain.FirstChanceException += CountExceptions;
        try
        {
            date = (CogsDate)CogsPrimitiveCodec.ReadXml(lexical, "cogsDate", typeof(CogsDate));
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= CountExceptions;
        }

        Assert.Equal(expectedType, date.UsedType);
        Assert.Equal(lexical.Trim(), date.ToString());
        Assert.Equal(0, formatExceptions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0000")]
    [InlineData("1970-13")]
    [InlineData("1970-02-30")]
    [InlineData("1970-01-01Z")]
    [InlineData("1970-01-01T00:00:00")]
    [InlineData("P1Y")]
    public void InvalidCogsDateXmlReportsTheLexicalValue(string lexical)
    {
        var error = Assert.Throws<System.Xml.XmlException>(() =>
            CogsPrimitiveCodec.ReadXml(lexical, "cogsDate", typeof(CogsDate)));
        Assert.Contains($"Malformed cogsDate value '{lexical}'", error.Message);
    }

    [Fact]
    public void GeneratedRuntimeUsesStructuredGregorianJsonAndLexicalXml()
    {
        GYear year = Read<GYear>("""{"Year":-2147483648,"Timezone":"+05:30"}""", "gYear");
        Assert.Equal(int.MinValue, year.Year);
        Assert.Equal("+05:30", year.Timezone);
        Assert.Equal("-2147483648+05:30", CogsPrimitiveCodec.WriteXml(year, "gYear"));
        AssertJson("""{"Year":-2147483648,"Timezone":"+05:30"}""", Write(year, "gYear"));

        GYearMonth yearMonth = Read<GYearMonth>(
            """{"Year":2147483647,"Month":2,"Timezone":"Z"}""",
            "gYearMonth");
        Assert.Equal("2147483647-02Z", CogsPrimitiveCodec.WriteXml(yearMonth, "gYearMonth"));
        AssertJson("""{"Year":2147483647,"Month":2,"Timezone":"Z"}""",
            Write(yearMonth, "gYearMonth"));

        GMonthDay monthDay = Read<GMonthDay>(
            """{"Month":2,"Day":29,"Timezone":"-14:00"}""",
            "gMonthDay");
        Assert.Equal("--02-29-14:00", CogsPrimitiveCodec.WriteXml(monthDay, "gMonthDay"));
        AssertJson("""{"Month":2,"Day":29,"Timezone":"-14:00"}""",
            Write(monthDay, "gMonthDay"));

        GDay day = Read<GDay>("""{"Day":31}""", "gDay");
        Assert.Equal("---31", CogsPrimitiveCodec.WriteXml(day, "gDay"));
        AssertJson("""{"Day":31}""", Write(day, "gDay"));

        GMonth month = Read<GMonth>("""{"Month":12,"Timezone":"+00:00"}""", "gMonth");
        Assert.Equal("--12--+00:00", CogsPrimitiveCodec.WriteXml(month, "gMonth"));
        AssertJson("""{"Month":12,"Timezone":"+00:00"}""", Write(month, "gMonth"));

        CogsDate cogsDate = Read<CogsDate>(
            """{"GYearMonth":{"Year":2147483647,"Month":2,"Timezone":"Z"}}""",
            "cogsDate");
        Assert.Equal(CogsDateType.GYearMonth, cogsDate.UsedType);
        Assert.Equal("2147483647-02Z", CogsPrimitiveCodec.WriteXml(cogsDate, "cogsDate"));
        AssertJson(
            """{"GYearMonth":{"Year":2147483647,"Month":2,"Timezone":"Z"}}""",
            Write(cogsDate, "cogsDate"));

        Assert.Throws<JsonException>(() => Read<GYear>("""{"Year":1,"Unknown":2}""", "gYear"));
        Assert.Throws<JsonException>(() => Read<GYear>("""{"Year":1,"Year":2}""", "gYear"));
        Assert.Throws<JsonException>(() => Read<GYear>("""{"Year":0}""", "gYear"));
        Assert.Throws<JsonException>(() => Read<GYear>("""{"Year":2147483648}""", "gYear"));
        Assert.Throws<JsonException>(() => Read<GMonthDay>("""{"Month":2,"Day":30}""", "gMonthDay"));
        Assert.Throws<JsonException>(() => Read<GMonth>("""{"Month":1,"Timezone":"15:00"}""", "gMonth"));

        static T Read<T>(string json, string dataType)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return (T)CogsPrimitiveCodec.ReadJson(document.RootElement, dataType, typeof(T));
        }

        static string Write(object value, string dataType)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                CogsPrimitiveCodec.WriteJson(writer, value, dataType);
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        static void AssertJson(string expected, string actual)
        {
            using JsonDocument expectedDocument = JsonDocument.Parse(expected);
            using JsonDocument actualDocument = JsonDocument.Parse(actual);
            Assert.True(JsonElement.DeepEquals(expectedDocument.RootElement, actualDocument.RootElement),
                $"Expected JSON {expected}, actual JSON {actual}.");
        }
    }

    [Fact]
    public void GeneratedRuntimeCreatesInvariantTypedRdfLiterals()
    {
        var graph = new Graph();

        ILiteralNode year = CogsPrimitiveCodec.CreateRdfLiteral(
            graph,
            new GYear(-2147483648, "+05:30"),
            "gYear");
        Assert.Equal("-2147483648+05:30", year.Value);
        Assert.Equal(NamespaceMapper.XMLSCHEMA + "gYear", year.DataType?.AbsoluteUri);

        ILiteralNode date = CogsPrimitiveCodec.CreateRdfLiteral(
            graph,
            new CogsDate(new GYearMonth(2147483647, 2, "Z")),
            "cogsDate");
        Assert.Equal("2147483647-02Z", date.Value);
        Assert.Equal(NamespaceMapper.XMLSCHEMA + "gYearMonth", date.DataType?.AbsoluteUri);

        ILiteralNode integer = CogsPrimitiveCodec.CreateRdfLiteral(graph, 1234, "int");
        Assert.Equal("1234", integer.Value);
        Assert.Equal(NamespaceMapper.XMLSCHEMA + "int", integer.DataType?.AbsoluteUri);

        ILiteralNode text = CogsPrimitiveCodec.CreateRdfLiteral(graph, "value", "string");
        Assert.Equal(NamespaceMapper.XMLSCHEMA + "string", text.DataType?.AbsoluteUri);

        ILiteralNode language = CogsPrimitiveCodec.CreateRdfLiteral(
            graph,
            new LangString("en-US", "value"),
            "langString");
        Assert.Equal("en-us", language.Language);
        Assert.Equal("value", language.Value);
    }

    private static CogsModel BuildRdfNullCheckModel(bool ordered = false) => BuildModel(dto =>
    {
        var value = dto.ReusableDataTypes.Single(x => x.Name == "ValueObject");
        value.Properties.Clear();
        foreach (var (type, _, suffix) in RdfValueTypes)
            AddProperties(type, suffix);
        foreach (var (type, suffix) in RdfReferencePrimitives)
            AddProperties(type, suffix);
        value.Properties.Add(DtoProperty("NestedValue", "ValueObject"));
        value.Properties.Add(DtoProperty("NestedValues", "ValueObject", maximum: "n"));
        value.Properties.Add(DtoProperty("RelatedItem", "DerivedItem"));
        value.Properties.Add(DtoProperty("RelatedItems", "DerivedItem", maximum: "n"));
        if (ordered)
        {
            foreach (var property in value.Properties)
                if (property.MaxCardinality != "1") property.Ordered = "true";
            var names = DtoProperty("Names", "string", maximum: "n");
            names.Ordered = "true";
            dto.ItemTypes.Single(type => type.Name == "BaseItem").Properties.Add(names);
            var requiredNames = DtoProperty("RequiredNames", "string", "2", "n");
            requiredNames.Ordered = "true";
            dto.ItemTypes.Single(type => type.Name == "BaseItem").Properties.Add(requiredNames);
        }

        void AddProperties(string type, string suffix)
        {
            value.Properties.Add(DtoProperty("Required" + suffix, type, "1", "1"));
            value.Properties.Add(DtoProperty("Optional" + suffix, type));
            value.Properties.Add(DtoProperty(suffix + "Values", type, maximum: "n"));
        }
    });

    private static void RunDotNet(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
        using Process process = Process.Start(startInfo);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        bool completed = process.WaitForExit(60_000);
        if (!completed)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        Assert.True(completed && process.ExitCode == 0,
            $"dotnet {string.Join(" ", arguments)} failed or timed out.\n" +
            stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }

    private const string RdfNullCheckProbe = """
        using System;
        using System.Collections;
        using System.Globalization;
        using System.Linq;
        using System.Numerics;
        using Cogs.SimpleTypes;
        using Test.Generated;
        using VDS.RDF;

        const string termBase = "https://example.org/test#";
        var cases = new (string Suffix, string Type)[] {
        __CASES__
        };
        var value = new ValueObject();
        var expected = new Graph();
        var subject = expected.CreateBlankNode();
        expected.Assert(new Triple(subject,
            expected.CreateUriNode(UriFactory.Create(NamespaceMapper.RDF + "type")),
            expected.CreateUriNode(UriFactory.Create(termBase + "ValueObject"))));
        foreach (var (suffix, type) in cases)
        {
            object first = Sample(type, false), second = Sample(type, true);
            typeof(ValueObject).GetProperty("Required" + suffix)!.SetValue(value, first);
            var list = (IList)typeof(ValueObject).GetProperty(suffix + "Values")!.GetValue(value)!;
            list.Add(first);
            list.Add(second);
            Add("required" + suffix, type, Lexical(first));
            Add(char.ToLowerInvariant(suffix[0]) + suffix[1..] + "Values", type, Lexical(first), Lexical(second));
        }
        value.RequiredString = "required";
        value.StringValues.AddRange(["first", null!, "last"]);
        value.RequiredUri = "relative/path";
        Add("requiredString", "string", "required");
        Add("stringValues", "string", "first", "last");
        Add("requiredUri", "anyURI", "relative/path");
        Check();

        foreach (var (suffix, type) in cases)
        {
            object sample = Sample(type, false);
            typeof(ValueObject).GetProperty("Optional" + suffix)!.SetValue(value, sample);
            Add("optional" + suffix, type, Lexical(sample));
        }
        value.OptionalString = "optional";
        Add("optionalString", "string", "optional");
        Check();
        Console.WriteLine("PASS generated RDF: zero/false, null omission, repeated values, precision, and typed literals");

        void Check()
        {
            var actual = new Graph();
            value.AddTriples(actual);
            if (!actual.Equals(expected)) throw new Exception("Generated RDF differs from the expected graph.");
        }

        void Add(string property, string type, params string[] lexemes)
        {
            foreach (string lexical in lexemes)
                expected.Assert(new Triple(subject,
                    expected.CreateUriNode(UriFactory.Create(termBase + property)),
                    expected.CreateLiteralNode(lexical, UriFactory.Create(NamespaceMapper.XMLSCHEMA + type))));
        }

        static string Lexical(object value) => value switch
        {
            bool flag => flag ? "true" : "false",
            TimeSpan elapsed => System.Xml.XmlConvert.ToString(elapsed),
            DateTimeOffset instant => instant.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFF'Z'", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("HH:mm:ss.FFFFFF", CultureInfo.InvariantCulture),
            _ => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture)
        };

        static object Sample(string type, bool alternate) => type switch
        {
            "boolean" => alternate,
            "float" => alternate ? 1f : 0f,
            "double" => alternate ? 1d : 0d,
            "int" => alternate ? 1 : 0,
            "long" => alternate ? 1L : 0L,
            "unsignedLong" => alternate ? 1UL : 0UL,
            "decimal" => alternate ? 123.125m : 0m,
            "duration" => TimeSpan.FromMilliseconds(alternate ? -123 : 0),
            "dateTime" => DateTimeOffset.UnixEpoch.AddMilliseconds(alternate ? 123 : 0),
            "date" => new DateOnly(alternate ? 2024 : 1, 1, 1),
            "time" => new TimeOnly(alternate ? 123450 : 0),
            _ => (alternate ? 9007199254740991L : 1L) * (type is "negativeInteger" or "nonPositiveInteger" ? -1 : 1),
        };
        """;

    private const string OrderedRdfProbe = """
        using System;
        using System.Collections;
        using System.Linq;
        using Cogs.SimpleTypes;
        using Test.Generated;
        using VDS.RDF;
        const string ns = "https://example.org/test#";
        var cases = new (string Suffix, string Type)[] { __CASES__ };
        var value = NewValue();
        foreach (var (suffix, type) in cases)
        {
            var list = (IList)typeof(ValueObject).GetProperty(suffix + "Values")!.GetValue(value)!;
            list.Add(Sample(type)); list.Add(Sample(type));
        }
        var related = new DerivedItem { ID = "related", AgencyURI = "urn:agency" };
        value.RelatedItems.AddRange([related, related]);
        value.NestedValues.Add(NewValue());
        var graph = new Graph();
        INode subject = value.AddTriples(graph);
        foreach (var (suffix, type) in cases)
        {
            string local = char.ToLowerInvariant(suffix[0]) + suffix[1..] + "Values";
            Check(subject, local, [CogsPrimitiveCodec.CreateRdfLiteral(graph, Sample(type), type),
                CogsPrimitiveCodec.CreateRdfLiteral(graph, Sample(type), type)]);
        }
        INode relatedNode = graph.CreateUriNode(UriFactory.Create(RdfUriFactory.GetUri(related)));
        Check(subject, "relatedItems", [relatedNode, relatedNode]);
        INode nested = graph.GetTriplesWithSubjectPredicate(subject, Node("nestedValues")).Single().Object;
        Check(subject, "nestedValues", [nested]);
        Check(nested, "nestedValues", []);
        related.Names.AddRange(["alpha", "beta", "alpha"]);
        var container = new ItemContainer(); container.Items.Add(related);
        graph = (Graph)container.MakeRdfGraph();
        Check(relatedNode, "names", [graph.CreateLiteralNode("alpha"), graph.CreateLiteralNode("beta"), graph.CreateLiteralNode("alpha")]);
        // Serialization does not enforce modeled occurrence bounds. A required
        // empty list remains explicit and is rejected later by SHACL.
        Check(relatedNode, "requiredNames", [], required: true);
        Console.WriteLine("PASS ordered RDF: all primitives, duplicates, empty lists, items, nested composites, inherited fields");

        IUriNode Node(string local) => graph.CreateUriNode(UriFactory.Create(ns + local));
        ValueObject NewValue()
        {
            var result = new ValueObject();
            foreach (var (suffix, type) in cases)
                typeof(ValueObject).GetProperty("Required" + suffix)!.SetValue(result, Sample(type));
            return result;
        }
        void Check(INode owner, string local, INode[] expected, bool required = false)
        {
            var heads = graph.GetTriplesWithSubjectPredicate(owner, Node(local + "List")).ToArray();
            if (expected.Length == 0 && !required)
            {
                if (heads.Length != 0) throw new Exception("Empty optional list was emitted: " + local);
            }
            else if (!graph.GetListItems(heads.Single().Object).SequenceEqual(expected))
                throw new Exception("Wrong ordered values: " + local);
            var projected = graph.GetTriplesWithSubjectPredicate(owner, Node(local)).Select(t => t.Object).ToHashSet();
            if (!projected.SetEquals(expected)) throw new Exception("Wrong membership projection: " + local);
        }
        object Sample(string type) => type switch
        {
            "string" => "quoted \"Unicode é\"\ntext", "anyURI" => "relative/path", "language" => "en-GB", "boolean" => false,
            "int" => 0, "long" => 9007199254740991L, "unsignedLong" => 9007199254740991UL,
            "nonPositiveInteger" => -1L, "negativeInteger" => -1L, "nonNegativeInteger" => 0L, "positiveInteger" => 1L,
            "float" => 0.5f, "double" => 0.25d, "decimal" => 123.125m,
            "dateTime" => DateTimeOffset.UnixEpoch, "date" => new DateOnly(2024, 2, 29),
            "time" => new TimeOnly(12, 30), "duration" => TimeSpan.FromMilliseconds(-123),
            "gYear" => new GYear(-2147483648, "Z"), "gYearMonth" => new GYearMonth(2147483647, 2, "+14:00"),
            "gMonthDay" => new GMonthDay(2, 29), "gDay" => new GDay(31), "gMonth" => new GMonth(12),
            "langString" => new LangString("en", "hello"), "cogsDate" => new CogsDate(new GYear(2024, "Z")),
            _ => throw new Exception(type)
        };
        """;

    private static CogsModel BuildModel(
        Action<Cogs.Dto.CogsDtoModel> customize = null,
        bool hyphenatedNames = false)
    {
        var dto = new Cogs.Dto.CogsDtoModel();
        AddSetting(dto, "CogsVersion", "2.0");
        AddSetting(dto, "Title", "Test Model");
        AddSetting(dto, "ShortTitle", "Test");
        AddSetting(dto, "Slug", "test_model");
        AddSetting(dto, "Description", "C# publisher test model");
        AddSetting(dto, "Version", "2.3.4-rc.1");
        AddSetting(dto, "Author", "COGS tests");
        AddSetting(dto, "Copyright", "");
        AddSetting(dto, "NamespaceUrl", "https://example.org/test");
        AddSetting(dto, "NamespacePrefix", "test");
        AddSetting(dto, "CSharpNamespace", "Test.Generated");

        dto.Identification.Add(DtoProperty("ID", "string", "1", "1"));
        dto.IdentificationMixin.Add(DtoProperty("AgencyURI", "anyURI", "1", "1"));

        var baseItem = new Cogs.Dto.ItemType
        {
            Name = hyphenatedNames ? "Base-Item" : "BaseItem",
            Description = "Abstract base",
            IsAbstract = true,
        };
        baseItem.Properties.Add(DtoProperty(hyphenatedNames ? "Display-Name" : "DisplayName", "string"));
        dto.ItemTypes.Add(baseItem);
        dto.ItemTypes.Add(new Cogs.Dto.ItemType
        {
            Name = "DerivedItem",
            Description = "Concrete item",
            Extends = baseItem.Name,
        });

        var value = new Cogs.Dto.DataType { Name = "ValueObject", Description = "Lossless primitive values" };
        value.Properties.Add(DtoProperty("ExactDecimal", "decimal", minInclusive: "-12345678901234567890.123"));
        value.Properties.Add(DtoProperty("ArbitraryInteger", "positiveInteger"));
        value.Properties.Add(DtoProperty("FullDuration", "duration"));
        value.Properties.Add(DtoProperty("Moment", "dateTime"));
        value.Properties.Add(DtoProperty("Enabled", "boolean"));
        value.Properties.Add(DtoProperty("Count", "int"));
        value.Properties.Add(DtoProperty("Code", "string", pattern: @"[A-Z]{2}\.[0-9]{2}"));
        dto.ReusableDataTypes.Add(value);
        customize?.Invoke(dto);
        CogsBuildResult result = new CogsModelBuilder().BuildResult(dto);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return Assert.IsType<CogsModel>(result.Model);
    }

    private static Cogs.Dto.Property DtoProperty(
        string name,
        string dataType,
        string minimum = "0",
        string maximum = "1",
        string pattern = "",
        string minInclusive = "") => new()
        {
            Name = name,
            DataType = dataType,
            MinCardinality = minimum,
            MaxCardinality = maximum,
            Pattern = pattern,
            MinInclusive = minInclusive,
        };

    private static void AddSetting(Cogs.Dto.CogsDtoModel dto, string key, string value) =>
        dto.Settings.Add(new Cogs.Dto.Setting { Key = key, Value = value });

    private static void WithTemporaryDirectory(Action<string> action)
    {
        string path = Path.Combine(Path.GetTempPath(), "cogs-csharp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try { action(path); }
        finally { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
    }
}
