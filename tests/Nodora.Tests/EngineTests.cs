using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NodoraEngine;
using Xunit;

namespace NodoraEngine.Tests
{
    public class EngineTests
    {
        private static Engine EngineWith(Func<FunctionArguments, object> function)
        {
            return new Engine().Register(
                new FunctionSpec("host", "f")
                {
                    Parameters =
                    {
                        new FunctionParameter("a", NodoraType.Any) { IsOptional = true },
                        new FunctionParameter("b", NodoraType.Any) { IsOptional = true },
                    },
                },
                function);
        }

        private static EvaluationResult Run(Engine engine, string expression, object input = null)
        {
            using var evaluator = engine.CreateEvaluator(engine.Compile("rule R { out r = " + expression + " }"));
            return evaluator.Evaluate("R", input);
        }

        private static JsonElement Eval(Engine engine, string expression, object input = null)
        {
            return Run(engine, expression, input).Outputs["r"];
        }

        private static void Await(string what, Func<bool> condition)
        {
            for (int i = 0; i < 200 && !condition(); i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(10);
            }
            Assert.True(condition(), what);
        }

        [Fact]
        public void CallsTypedFunctions()
        {
            using var engine = new Engine()
                .Register("host", "zero", () => 0)
                .Register("host", "not", (bool b) => !b)
                .Register("host", "add", (double a, double b) => a + b)
                .Register("host", "join", (string[] parts, string by, int? times) =>
                    string.Join(by, Enumerable.Repeat(parts, times ?? 1).SelectMany(p => p)))
                .Register("host", "sum", (int a, int b, int c, int d) => a + b + c + d)
                .Register("", "answer", () => 42);

            Assert.Equal(0, Eval(engine, "host::zero()").GetInt32());
            Assert.False(Eval(engine, "host::not(true)").GetBoolean());
            Assert.Equal(3.5, Eval(engine, "host::add(input.x, input.y)", new { x = 1.5, y = 2 }).GetDouble());
            Assert.Equal(6, Eval(engine, "host::add(host::add(1, 2), 3)").GetInt32());
            Assert.Equal("a-b", Eval(engine, "host::join([\"a\", \"b\"], \"-\")").GetString());
            Assert.Equal("a-b-a-b", Eval(engine, "host::join([\"a\", \"b\"], \"-\", 2)").GetString());
            Assert.Equal("a-b", Eval(engine, "host::join([\"a\", \"b\"], \"-\", input.n)", new { n = (int?)null }).GetString());
            Assert.Equal(10, Eval(engine, "host::sum(1, 2, 3, 4)").GetInt32());
            Assert.Equal(42, Eval(engine, "answer()").GetInt32());
        }

        private static string Shout(string text) => text.ToUpperInvariant();

        [Fact]
        public void CallsMethodGroups()
        {
            using var engine = new Engine();
            engine.Register<string, string>("host", "shout", Shout);
            engine.Register<string, string>("host", "echo", "x".Insert0);
            Assert.Equal("HI", Eval(engine, "host::shout(\"hi\")").GetString());
            Assert.Equal("hi", Eval(engine, "host::echo(\"hi\")").GetString());
        }

        [Fact]
        public void TypedFunctionsAreTypeChecked()
        {
            using var engine = new Engine().Register("host", "f", (List<string> a, bool? b) => "ok");
            Assert.Equal("ok", Eval(engine, "host::f([])").GetString());
            Assert.Throws<NodoraException>(() => Eval(engine, "host::f()"));
            Assert.Throws<NodoraException>(() => Eval(engine, "host::f(\"a\")"));
            Assert.Throws<NodoraException>(() => Eval(engine, "host::f([1])"));
            Assert.Throws<NodoraException>(() => Eval(engine, "host::f([], 1)"));
            Assert.Throws<NodoraException>(() => Eval(engine, "host::f([]) + 1"));
        }

        [Theory]
        [InlineData(typeof(string), "string")]
        [InlineData(typeof(decimal?), "number")]
        [InlineData(typeof(byte[]), "string")]
        [InlineData(typeof(int[][]), "array<array<number>>")]
        [InlineData(typeof(IReadOnlyList<bool>), "array<bool>")]
        [InlineData(typeof(Dictionary<string, int>), "object")]
        [InlineData(typeof(DayOfWeek), "any")]
        [InlineData(typeof(object), "any")]
        [InlineData(typeof(JsonElement), "any")]
        public void InfersTypes(Type type, string expected)
        {
            Assert.Equal(expected, NodoraType.From(type).ToString());
        }

        [Fact]
        public void ComposesTypes()
        {
            var type = NodoraType.ArrayOf(NodoraType.AnyOf(NodoraType.String, NodoraType.Number));
            Assert.Equal("array<string|number>", type.ToString());
            Assert.Throws<ArgumentException>(() => NodoraType.AnyOf());

            using var engine = new Engine().Register(
                new FunctionSpec("f")
                {
                    Parameters = { new FunctionParameter("a", type) },
                    ReturnType = NodoraType.String,
                },
                args => "ok");
            Assert.Equal("ok", Eval(engine, "f([\"a\", 1])").GetString());
            Assert.Throws<NodoraException>(() => Eval(engine, "f([true])"));
        }

        [Fact]
        public void ReadsArguments()
        {
            int count = -1;
            using var engine = EngineWith(args =>
            {
                count = args.Count;
                return args.Count == 0 ? null : (object)args[0];
            });

            Assert.Equal(JsonValueKind.Null, Eval(engine, "host::f()").ValueKind);
            Assert.Equal(0, count);
            Eval(engine, "host::f(null, 1)");
            Assert.Equal(2, count);
            Eval(engine, "host::f(input.missing, 1)");
            Assert.Equal(2, count);
            Eval(engine, "host::f(1, input.missing)");
            Assert.Equal(1, count);

            string text = "čćž 日本 😀 \0 \" <&>";
            Assert.Equal(text, Eval(engine, "host::f(input.x)", new { x = text }).GetString());
            Assert.Equal(
                "{\"k\":[1,true,null,\"a\"]}",
                Eval(engine, "host::f({\"k\": [1, true, null, \"a\"]})").GetRawText());
        }

        [Fact]
        public void ArgumentErrors()
        {
            using var engine = EngineWith(args =>
            {
                Assert.Throws<NodoraException>(() => args.Get<int>(0));
                Assert.Throws<ArgumentOutOfRangeException>(() => args.Get<int>(1));
                Assert.Throws<ArgumentOutOfRangeException>(() => args[-1]);
                Assert.Equal(0, args.GetOrDefault<int>(1));
                return "ok";
            });
            Assert.Equal("ok", Eval(engine, "host::f(\"a\")").GetString());
        }

        [Fact]
        public void SerializesResults()
        {
            using (var engine = EngineWith(args => new { value = 7, reasons = new[] { "new" } }))
            {
                Assert.Equal("{\"reasons\":[\"new\"],\"value\":7}", Eval(engine, "host::f()").GetRawText());
            }
            using (var engine = EngineWith(args => null))
            {
                Assert.Equal(JsonValueKind.Null, Eval(engine, "host::f()").ValueKind);
            }
            using (var engine = EngineWith(args => Undefined.Value))
            {
                Assert.False(Eval(engine, "is_defined(host::f())").GetBoolean());
                Assert.False(Run(engine, "host::f()").Outputs.ContainsKey("r"));
            }
            using (var engine = EngineWith(args => double.NaN))
            {
                Assert.Throws<NodoraException>(() => Eval(engine, "host::f()"));
            }
        }

        [Fact]
        public void UndefinedRequiredArgumentsSkipTheCall()
        {
            int calls = 0;
            using var engine = new Engine().Register("host", "f", (int a) => ++calls);
            Assert.False(Run(engine, "host::f(input.missing)").Outputs.ContainsKey("r"));
            Assert.Equal(0, calls);
        }

        [Fact]
        public void NotCalledWhileCompiling()
        {
            int calls = 0;
            using var engine = new Engine().Register("host", "f", () => ++calls);
            engine.Compile("rule R { out r = host::f() }");
            Assert.Equal(0, calls);
        }

        [Fact]
        public void ExceptionsFailTheEvaluation()
        {
            var failure = new InvalidOperationException("boom");
            using var engine = EngineWith(args => throw failure);

            var e = Assert.Throws<NodoraException>(() => Eval(engine, "host::f()"));
            Assert.Contains("host::f: boom", e.Message);
            Assert.Same(failure, e.InnerException);

            // not carried over to an unrelated failure
            using var evaluator = engine.CreateEvaluator(engine.Compile("rule R { out v = 1 }"));
            e = Assert.Throws<NodoraException>(() => evaluator.Evaluate("Missing", null));
            Assert.Null(e.InnerException);
        }

        [Fact]
        public void AsynchronousFunctionsAreRejected()
        {
            using var engine = new Engine();
            Assert.Throws<ArgumentException>(() => engine.Register("host", "a", () => Task.FromResult(1)));
            Assert.Throws<ArgumentException>(() => engine.Register("host", "b", () => new ValueTask<int>(1)));
            engine.Register(new FunctionSpec("host", "c"), args => Task.FromResult(1));
            Assert.Throws<NodoraException>(() => Eval(engine, "host::c()"));
        }

        [Fact]
        public void FunctionsMayEvaluate()
        {
            using var engine = new Engine();
            var failure = new Exception("inner");
            engine.Register("host", "add", (int a, int b) => a + b);
            engine.Register("host", "nested", () => Eval(engine, "host::add(20, 22)"));
            engine.Register("host", "fails", new Func<int>(() => throw failure));
            engine.Register("host", "rethrows", () => Eval(engine, "host::fails()"));
            engine.Register("host", "recovers", () =>
            {
                Assert.Throws<NodoraException>(() => Eval(engine, "host::fails()"));
                return "recovered";
            });

            Assert.Equal(42, Eval(engine, "host::nested()").GetInt32());
            Assert.Equal("recovered", Eval(engine, "host::recovers()").GetString());
            var e = Assert.Throws<NodoraException>(() => Eval(engine, "host::rethrows()"));
            Assert.Same(failure, e.InnerException.InnerException);
        }

        [Fact]
        public void RejectsInvalidRegistrations()
        {
            using var engine = new Engine().Register("host", "f", () => 1);
            Assert.Throws<NodoraException>(() => engine.Register("host", "f", () => 2));
            Assert.Throws<NodoraException>(() => engine.Register("math", "abs", (int a) => 2));
            Assert.Throws<NodoraException>(() => engine.Register("host", "", () => 2));
            Assert.Throws<ArgumentNullException>(() => engine.Register(null, args => 2));
            Assert.Throws<ArgumentNullException>(() => engine.Register("host", "g", (Func<int>)null));
            Assert.Equal(1, Eval(engine, "host::f()").GetInt32());
        }

        [Fact]
        public void EnginesAreIsolated()
        {
            using var a = EngineWith(args => "a");
            using var b = EngineWith(args => "b");
            using var none = new Engine();
            Assert.Equal("a", Eval(a, "host::f()").GetString());
            Assert.Equal("b", Eval(b, "host::f()").GetString());
            var e = Assert.Throws<NodoraException>(() => Eval(none, "host::f()"));
            Assert.Contains("undefined function 'host::f'", e.Message);
        }

        [Fact]
        public void EvaluatingEngineProvidesTheFunctions()
        {
            using var real = EngineWith(args => "real");
            using var fake = EngineWith(args => "fake");
            var ruleset = real.Compile("rule R { out r = host::f() }");
            using var a = real.CreateEvaluator(ruleset);
            using var b = fake.CreateEvaluator(Ruleset.FromJson(ruleset.ToJson()));
            Assert.Equal("real", a.Evaluate("R", null).Outputs["r"].GetString());
            Assert.Equal("fake", b.Evaluate("R", null).Outputs["r"].GetString());
        }

        [Fact]
        public void RejectsNulCharacters()
        {
            using var engine = new Engine();
            Assert.Throws<NodoraException>(() => engine.Compile("rule R { out r = 1 }\0 garbage"));
        }

        private static readonly Dictionary<string, string> Schemas = new Dictionary<string, string>
        {
            ["test.schema"] = "T { x: number, u: U }\nU { y: string }",
        };

        [Fact]
        public void CompilesWithSchemas()
        {
            using var engine = new Engine();
            Ruleset ruleset = engine.Compile("rule R for T { out r = input.u.y }", Schemas);
            using var evaluator = engine.CreateEvaluator(Ruleset.FromJson(ruleset.ToJson()));

            var result = evaluator.Evaluate("R", new { x = 1, u = new { y = "ok" } });
            Assert.Equal("ok", result.Outputs["r"].GetString());

            var e = Assert.Throws<NodoraException>(() => evaluator.Evaluate("R", new { x = "1" }));
            Assert.Equal(
                "input does not match schema T:\n"
                + "  input.u: missing required field\n"
                + "  input.x: expected number, got string",
                e.Message);
        }

        [Fact]
        public void SchemaErrors()
        {
            using var engine = new Engine();
            const string typed = "rule R for T { out r = input.x }";
            foreach (var none in new[] { null, new Dictionary<string, string>() })
            {
                var noSchema = Assert.Throws<NodoraException>(() => engine.Compile(typed, none));
                Assert.Contains("no schema was provided", noSchema.Message);
            }

            var e = Assert.Throws<NodoraException>(
                () => engine.Compile("rule R for T { out r = input.z }", Schemas));
            Assert.Contains("unknown property 'z' on 'input' (T)", e.Message);

            var bad = new Dictionary<string, string>
            {
                ["b.schema"] = "B { x: Missing }",
                ["a.schema"] = "A {\n  x: Missing\n}",
            };
            e = Assert.Throws<NodoraException>(() => engine.Compile(typed, bad));
            Assert.Equal(
                "b.schema:1:8: unknown type \"Missing\"\na.schema:2:6: unknown type \"Missing\"",
                e.Message);

            Assert.Throws<ArgumentException>(
                () => engine.Compile(typed, new Dictionary<string, string> { ["a.schema"] = null }));
        }

        [Fact]
        public void DisposedObjectsCannotBeUsed()
        {
            var engine = EngineWith(args => "ok");
            var ruleset = engine.Compile("rule R { out r = host::f() }");
            var evaluator = engine.CreateEvaluator(ruleset);
            engine.Dispose();
            engine.Dispose();

            var e = Assert.Throws<ObjectDisposedException>(() => engine.Compile("rule R { out r = 1 }"));
            Assert.Equal("Engine", e.ObjectName);
            Assert.Throws<ObjectDisposedException>(() => engine.CreateEvaluator(ruleset));
            Assert.Throws<ObjectDisposedException>(() => engine.Register("host", "g", () => 1));

            Assert.Equal("ok", evaluator.Evaluate("R", null).Outputs["r"].GetString());
            evaluator.Dispose();
            evaluator.Dispose();
            Assert.Throws<ObjectDisposedException>(() => evaluator.Evaluate("R", null));
        }

        [Fact]
        public void EvaluatorsMayBeDisposedWhileEvaluating()
        {
            Evaluator evaluator = null;
            using var engine = EngineWith(args =>
            {
                evaluator.Dispose();
                return "ok";
            });
            evaluator = engine.CreateEvaluator(engine.Compile("rule R { out r = host::f() }"));
            Assert.Equal("ok", evaluator.Evaluate("R", null).Outputs["r"].GetString());
        }

        [Fact]
        public void EvaluatorsOutliveAbandonedEngines()
        {
            using var evaluator = AbandonEngine();
            for (int i = 0; i < 5; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.Equal("ok", evaluator.Evaluate("R", null).Outputs["r"].GetString());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Evaluator AbandonEngine()
        {
            var engine = EngineWith(args => "ok");
            return engine.CreateEvaluator(engine.Compile("rule R { out r = host::f() }"));
        }

        [Fact]
        public void AbandonedFunctionsAreReclaimed()
        {
            var captured = Enumerable.Range(0, 20).Select(_ => AbandonSelfReferencing()).ToList();
            Await("captured objects", () => captured.All(r => !r.IsAlive));
        }

        // The function refers to its engine and evaluator, and nothing is disposed.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference AbandonSelfReferencing()
        {
            var payload = new object();
            var engine = new Engine();
            object[] self = { engine, null, payload };
            engine.Register("host", "f", () => self.Length);
            var evaluator = engine.CreateEvaluator(engine.Compile("rule R { out r = host::f() }"));
            self[1] = evaluator;
            Assert.Equal(3, evaluator.Evaluate("R", null).Outputs["r"].GetInt32());
            return new WeakReference(payload);
        }
    }

    internal static class StringExtensions
    {
        // As a method group, it is a static method bound to its first argument.
        public static string Insert0(this string self, string text) => text;
    }
}
