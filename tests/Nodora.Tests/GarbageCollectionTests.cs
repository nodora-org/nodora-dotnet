using System;
using System.Collections.Generic;
using System.Threading;
using NodoraEngine;
using Xunit;

namespace NodoraEngine.Tests
{
    // Without native/linux.c and native/windows.c these crash the test process, on
    // Linux and on Windows with .NET 9+.
    public class GarbageCollectionTests
    {
        private const int Workers = 16;
        private static readonly TimeSpan Duration = TimeSpan.FromSeconds(5);

        [Fact]
        public void EvaluatesWhileCollecting()
        {
            Stress(collect: true, work: evaluate =>
            {
                for (int i = 0; i < 10; i++)
                {
                    evaluate();
                }
            });
        }

        // Constant collection leaves little time for calls. With fewer, threads are
        // more often suspended right as they enter or leave the engine.
        [Fact]
        public void EvaluatesWhileWorkersCollect()
        {
            Stress(collect: false, work: evaluate =>
            {
                for (int i = 0; i < 500; i++)
                {
                    evaluate();
                }
                GC.Collect();
            });
        }

        // A thread's first call into the engine is a special case.
        [Fact]
        public void EvaluatesOnNewThreadsWhileCollecting()
        {
            Stress(collect: true, work: evaluate =>
            {
                Exception failure = null;
                var thread = new Thread(() =>
                {
                    try
                    {
                        evaluate();
                    }
                    catch (Exception e)
                    {
                        failure = e;
                    }
                });
                thread.Start();
                thread.Join();
                if (failure != null)
                {
                    throw failure;
                }
            });
        }

        // Functions are managed code, called with Go frames below them.
        [Fact]
        public void CallsFunctionsWhileCollecting()
        {
            Stress(collect: true, rule: "host::run(input.n, 0)", work: evaluate => evaluate());
        }

        [Fact]
        public void FunctionsCollect()
        {
            Stress(collect: false, rule: "host::run(input.n, 1)", work: evaluate => evaluate());
        }

        [Fact]
        public void FunctionsThrowWhileCollecting()
        {
            Stress(collect: true, rule: "host::run(input.n, 2)", work: evaluate =>
            {
                var e = Assert.Throws<NodoraException>(evaluate);
                Assert.IsType<InvalidOperationException>(e.InnerException);
            });
        }

        [Fact]
        public void FunctionsEvaluateWhileCollecting()
        {
            Stress(collect: true, rule: "host::run(input.n, 3)", work: evaluate => evaluate());
        }

        [Fact]
        public void CallsFunctionsOnNewThreadsWhileCollecting()
        {
            Stress(collect: true, rule: "host::run(input.n, 0)", work: evaluate =>
            {
                Exception failure = null;
                var thread = new Thread(() =>
                {
                    failure = Record.Exception(evaluate);
                });
                thread.Start();
                thread.Join();
                Assert.Null(failure);
            });
        }

        private static long _sink;

        // Such a loop has no safe points, so it only stops when its thread is
        // signalled: with the signal blocked, a collection has to wait for it.
        [Fact]
        public void BusyFunctionsDoNotHoldUpCollection()
        {
            using var engine = new Engine();
            using var started = new ManualResetEventSlim();
            engine.Register("host", "spin", () =>
            {
                started.Set();
                long sum = 0;
                for (long i = 0; i < 2_000_000_000; i++)
                {
                    sum += i ^ (sum >> 3);
                }
                _sink = sum;
                return 1;
            });
            using var evaluator = engine.CreateEvaluator(engine.Compile("rule R { out r = host::spin() }"));

            var thread = new Thread(() => evaluator.Evaluate("R", null));
            thread.Start();
            started.Wait();
            Thread.Sleep(100);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            GC.Collect();
            var elapsed = watch.Elapsed;
            bool busy = thread.IsAlive;
            thread.Join();

            Assert.True(busy, "the function finished early");
            Assert.True(elapsed < TimeSpan.FromSeconds(1), "collection took " + elapsed);
        }

        private static int RunFunction(Evaluator nested, int n, int mode)
        {
            var garbage = new string[50];
            for (int i = 0; i < garbage.Length; i++)
            {
                garbage[i] = new string('x', i);
            }
            switch (mode)
            {
                case 1:
                    GC.Collect(0);
                    break;
                case 2:
                    throw new InvalidOperationException("expected");
                case 3:
                    return nested.Evaluate("N", new { n }).Outputs["doubled"].GetInt32();
            }
            GC.KeepAlive(garbage);
            return n * 2;
        }

        private static void Stress(bool collect, Action<Action> work, string rule = "input.n * 2")
        {
            using var engine = new Engine();
            using var nested = engine.CreateEvaluator(engine.Compile("rule N { out doubled = input.n * 2 }"));
            engine.Register("host", "run", (int n, int mode) => RunFunction(nested, n, mode));
            var ruleset = engine.Compile("rule R { out doubled = " + rule + " }");
            using var evaluator = engine.CreateEvaluator(ruleset);

            var failures = new List<Exception>();
            var stop = new ManualResetEventSlim();
            var threads = new List<Thread>();

            void Run(Action body)
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        while (!stop.IsSet)
                        {
                            body();
                        }
                    }
                    catch (Exception e)
                    {
                        lock (failures)
                        {
                            failures.Add(e);
                        }
                        stop.Set();
                    }
                });
                thread.Start();
                threads.Add(thread);
            }

            for (int i = 0; i < Workers; i++)
            {
                int n = i;
                Run(() => work(() =>
                {
                    var result = evaluator.Evaluate("R", new { n });
                    Assert.Equal(n * 2, result.Outputs["doubled"].GetInt32());
                }));
            }
            if (collect)
            {
                Run(() => GC.Collect(0));
            }

            stop.Wait(Duration);
            stop.Set();
            threads.ForEach(t => t.Join());
            Assert.Empty(failures);
        }
    }
}
