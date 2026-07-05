using System.Text.Json;
using NodoraEngine;
using Xunit;

namespace NodoraEngine.Tests
{
    public class EvaluationTests
    {
        [Fact]
        public void CompilesAndEvaluatesABasicRule()
        {
            var ruleset = Nodora.Compile(@"
                rule AdultCheck {
                    out is_adult = input.age >= 18
                }
            ");

            using var evaluator = ruleset.CreateEvaluator();

            var adult = evaluator.Evaluate("AdultCheck", new { age = 21 });
            Assert.True(adult.Outputs["is_adult"].GetBoolean());

            var minor = evaluator.Evaluate("AdultCheck", new { age = 12 });
            Assert.False(minor.Outputs["is_adult"].GetBoolean());
        }

        [Fact]
        public void ReusesOneEvaluatorAcrossInputs()
        {
            var ruleset = Nodora.Compile(@"
                rule Total {
                    out doubled = input.n * 2
                }
            ");
            using var evaluator = ruleset.CreateEvaluator();

            for (int n = 0; n < 5; n++)
            {
                var r = evaluator.Evaluate("Total", new { n });
                Assert.Equal(n * 2, r.Outputs["doubled"].GetInt32());
            }
        }

        [Fact]
        public void EmitsSignals()
        {
            var ruleset = Nodora.Compile(@"
                signal Greet(name)
                rule Hello {
                    emit Greet(input.name)
                }
            ");

            using var evaluator = ruleset.CreateEvaluator();
            var result = evaluator.Evaluate("Hello", new { name = "world" });

            Assert.Single(result.EmittedSignals);
            Assert.Equal("Greet", result.EmittedSignals[0].Name);
            Assert.Equal("world", result.EmittedSignals[0].Args[0].GetString());
        }

        [Fact]
        public void NoSignalWhenConditionFalse()
        {
            var ruleset = Nodora.Compile(@"
                signal Alarm(level)
                rule Guard {
                    emit Alarm(""hot"") when input.hot
                }
            ");
            using var evaluator = ruleset.CreateEvaluator();

            var quiet = evaluator.Evaluate("Guard", new { hot = false });
            Assert.Empty(quiet.EmittedSignals);

            var loud = evaluator.Evaluate("Guard", new { hot = true });
            Assert.Single(loud.EmittedSignals);
        }

        [Fact]
        public void CompileErrorIsReported()
        {
            Assert.Throws<NodoraException>(() => Nodora.Compile("rule Broken { out x = }"));
        }

        [Fact]
        public void RoundtripsRulesetJson()
        {
            var ruleset = Nodora.Compile("rule R { out v = 1 + 2 }");
            string json = ruleset.ToJson();

            var reloaded = Nodora.FromJson(json);
            using var evaluator = reloaded.CreateEvaluator();
            var result = evaluator.Evaluate("R", new { });
            Assert.Equal(3, result.Outputs["v"].GetInt32());
        }
    }
}
