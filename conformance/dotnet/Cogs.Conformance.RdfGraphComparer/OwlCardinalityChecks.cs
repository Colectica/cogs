// Copyright (c) 2026 Colectica. All rights reserved
// See the LICENSE file in the project root for more information.
using System.Globalization;
using System.Numerics;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace Cogs.Conformance.RdfGraphComparer;

// Checks the published RDF, before any machine-sized OWL object-model conversion.
// This is a generated-ontology integrity check, not a replacement OWL reasoner.
internal static class OwlCardinalityChecks
{
    private const string Owl = NamespaceMapper.OWL;
    private static readonly HashSet<string> Predicates = new(StringComparer.Ordinal)
    {
        Owl + "cardinality", Owl + "minCardinality", Owl + "maxCardinality",
        Owl + "qualifiedCardinality", Owl + "minQualifiedCardinality", Owl + "maxQualifiedCardinality"
    };

    internal static Result Validate(IGraph graph, string path)
    {
        var diagnostics = new List<string>();
        BigInteger largest = BigInteger.Zero;
        foreach (var group in graph.Triples.Where(t => t.Predicate is IUriNode uri
                     && Predicates.Contains(uri.Uri.AbsoluteUri)).GroupBy(t => t.Subject))
        {
            Triple[] bounds = group.ToArray();
            if (bounds.Length != 1) Error("must contain exactly one cardinality constraint");
            if (!Objects(group.Key, NamespaceMapper.RDF + "type").Contains(Node(Owl + "Restriction")))
                Error("must be declared owl:Restriction");
            INode[] properties = Objects(group.Key, Owl + "onProperty");
            if (properties.Length != 1 || properties[0] is not IUriNode)
                Error("must have exactly one IRI owl:onProperty");

            foreach (Triple bound in bounds)
            {
                if (bound.Object is not ILiteralNode literal
                    || literal.DataType?.AbsoluteUri != NamespaceMapper.XMLSCHEMA + "nonNegativeInteger"
                    || literal.Value.Length == 0
                    || (literal.Value.Length > 1 && literal.Value[0] == '0')
                    || literal.Value.Any(c => c is < '0' or > '9')
                    || !BigInteger.TryParse(literal.Value, NumberStyles.None, CultureInfo.InvariantCulture, out BigInteger value))
                {
                    Error($"has a noncanonical xsd:nonNegativeInteger cardinality: {bound.Object}");
                    continue;
                }
                largest = BigInteger.Max(largest, value);
                string predicate = ((IUriNode)bound.Predicate).Uri.AbsoluteUri;
                bool qualified = predicate is Owl + "qualifiedCardinality" or Owl + "minQualifiedCardinality"
                    or Owl + "maxQualifiedCardinality";
                INode[] classes = Objects(group.Key, Owl + "onClass");
                INode[] datatypes = Objects(group.Key, Owl + "onDataRange");
                if (qualified)
                {
                    if (classes.Length + datatypes.Length != 1
                        || classes.Concat(datatypes).Any(n => n is not (IUriNode or IBlankNode)))
                        Error("must have exactly one resource owl:onClass or owl:onDataRange");
                    if (properties.Length == 1)
                    {
                        INode[] kinds = Objects(properties[0], NamespaceMapper.RDF + "type");
                        string expected = classes.Length == 1 ? "ObjectProperty" : "DatatypeProperty";
                        string other = classes.Length == 1 ? "DatatypeProperty" : "ObjectProperty";
                        if (!kinds.Contains(Node(Owl + expected)) || kinds.Contains(Node(Owl + other)))
                            Error("has a qualifier incompatible with the declared property kind");
                    }
                }
                else if (classes.Length + datatypes.Length != 0)
                    Error("has a range qualifier on an unqualified cardinality");
            }

            void Error(string message) => diagnostics.Add($"{path}: OWL cardinality restriction {group.Key} {message}.");
        }
        return new Result(diagnostics, largest);

        IUriNode Node(string iri) => graph.CreateUriNode(UriFactory.Create(iri));
        INode[] Objects(INode subject, string predicate) => graph.GetTriplesWithSubjectPredicate(subject, Node(predicate))
            .Select(t => t.Object).ToArray();
    }

    internal static void SelfTest()
    {
        const string huge = "999999999999999999999999999";
        const string header = """
            @prefix o: <http://www.w3.org/2002/07/owl#> .
            @prefix x: <http://www.w3.org/2001/XMLSchema#> .
            <urn:values> a o:DatatypeProperty .
            """;
        foreach (string predicate in Predicates)
        {
            string qualifier = predicate.Contains("Qualified", StringComparison.Ordinal) || predicate.EndsWith("#qualifiedCardinality", StringComparison.Ordinal)
                ? "; o:onDataRange x:string" : "";
            string valid = $"[] a o:Restriction; o:onProperty <urn:values>; <{predicate}> \"{huge}\"^^x:nonNegativeInteger {qualifier}.";
            Result result = Check(valid);
            if (result.Diagnostics.Count != 0 || result.Largest != BigInteger.Parse(huge, CultureInfo.InvariantCulture))
                throw new InvalidOperationException("An arbitrary-size OWL cardinality was not preserved.");
            foreach (string malformed in new[] { "-1", "01", "1.0", "+1", "1e3", "", " 1", "١" })
                Reject(valid.Replace(huge, malformed, StringComparison.Ordinal));
            Reject(valid.Replace("^^x:nonNegativeInteger", "^^x:integer", StringComparison.Ordinal));
            Reject(valid.Replace("a o:Restriction;", "", StringComparison.Ordinal));
            Reject(valid.Replace("o:onProperty <urn:values>;", "", StringComparison.Ordinal));
            Reject(valid.Replace($"\"{huge}\"^^x:nonNegativeInteger", "<urn:not-a-literal>", StringComparison.Ordinal));
            Reject(valid.Replace("; o:onProperty", "; o:maxCardinality \"3\"^^x:nonNegativeInteger; o:onProperty", StringComparison.Ordinal));
            if (qualifier.Length > 0)
            {
                Reject(valid.Replace(qualifier, "", StringComparison.Ordinal));
                Reject(valid.Replace("o:onDataRange", "o:onClass", StringComparison.Ordinal));
                Reject(valid.Replace(qualifier, qualifier + "; o:onClass <urn:Other>", StringComparison.Ordinal));
            }
            else Reject(valid.TrimEnd('.') + "; o:onDataRange x:string .");
        }

        Result Check(string turtle)
        {
            var graph = new Graph();
            new TurtleParser(TurtleSyntax.W3C, validateIris: true).Load(graph, new StringReader(header + "\n" + turtle));
            return Validate(graph, "self-test");
        }
        void Reject(string turtle)
        {
            if (Check(turtle).Diagnostics.Count == 0)
                throw new InvalidOperationException("Malformed OWL cardinality passed: " + turtle);
        }
    }

    internal sealed record Result(IReadOnlyList<string> Diagnostics, BigInteger Largest);
}
