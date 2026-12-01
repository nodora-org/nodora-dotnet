using System;
using System.Collections.Generic;
using System.Threading;
using NodoraEngine;
using Xunit;

namespace NodoraEngine.Tests
{
    // Without native/linux_signals.c these crash the test process on Linux.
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

        private static void Stress(bool collect, Action<Action> work)
        {
            var ruleset = Nodora.Compile("rule R { out doubled = input.n * 2 }");
            using var evaluator = ruleset.CreateEvaluator();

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
