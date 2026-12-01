// Run with: `dotnet run --project examples/Basic`

using System;
using NodoraEngine;

using var engine = new Engine();
var ruleset = engine.Compile(@"
    signal Greet(name)

    rule AdultCheck {
        out is_adult = input.age >= 18
        emit Greet(input.name)
    }
");

using var evaluator = engine.CreateEvaluator(ruleset);
var result = evaluator.Evaluate("AdultCheck", new { age = 21, name = "Alice" });

Console.WriteLine($"is_adult = {result.Outputs["is_adult"]}");

// Subscribe listeners to specific signals instead of switching over each one
var signals = new SignalDispatcher();
signals.On("Greet", s => Console.WriteLine($"Greetings, {s.Arg<string>(0)}!"));
signals.Dispatch(result);
