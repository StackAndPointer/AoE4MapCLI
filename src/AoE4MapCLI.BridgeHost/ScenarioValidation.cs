using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object ValidateMap(object scene)
        {
            enterStage("Scenario.CheckForErrors");
            var node = TypeOf(Blueprints + "IBlueprintNode");
            var componentized = TypeOf(Blueprints + "IComponentizedBlueprint");
            var validatable = TypeOf(Blueprints + "IValidatableBlueprint");
            var check = validatable.GetMethod("CheckForErrors");
            var issues = new List<object>();
            int nodes = 0, validators = 0, errors = 0, total = 0;
            var bySeverity = new Dictionary<string, int>();

            void Report(object blueprint, string path, string property, string severity, string message)
            {
                total++;
                if (severity == "Error") errors++;
                bySeverity.TryGetValue(severity, out var count);
                bySeverity[severity] = count + 1;
                if (issues.Count < 200) issues.Add(new {
                    path, type = blueprint.GetType().Name, name = ObjectName(blueprint), property, severity, message
                });
            }

            // ScenarioControl.CheckForErrors walks children and components before each node,
            // then traverses player slots separately. The template may have no player component.
            void Visit(object obj, string path, bool properties)
            {
                void Walk(Type contract, string collection)
                {
                    if (!contract.IsInstanceOfType(obj)) return;
                    var children = contract.GetProperty(collection).GetValue(obj);
                    int i = 0;
                    foreach (var child in Items(children)) Visit(child, $"{path}.{collection}[{i++}]", properties);
                }
                Walk(node, "Children");
                Walk(componentized, "Components");
                if (!properties)
                {
                    nodes++;
                    if (!validatable.IsInstanceOfType(obj)) return;
                    validators++;
                    object result = check.Invoke(obj, null);
                    if (result == null) return;
                    foreach (var item in Items(result))
                        Report(obj, path, null, Get(item, "Severity").ToString(), (string)Get(item, "Message"));
                }
                else if (obj is IDataErrorInfo data)
                {
                    foreach (PropertyDescriptor p in TypeDescriptor.GetProperties(obj))
                    {
                        string message = data[p.Name];
                        if (!String.IsNullOrEmpty(message)) Report(obj, path, p.Name, "Error", message);
                    }
                }
            }

            var players = GetComponent(scene, TypeOf(Blueprints + "ScenarioPlayerBlueprintComponent"));
            foreach (bool properties in new[] { false, true })
            {
                Visit(scene, "scenario", properties);
                if (players != null)
                    foreach (var player in Items(Get(players, "Players")))
                        Visit(player, $"player[{Convert.ToInt32(Get(player, "PlayerID")) - 999}]", properties);
            }
            return new { ok = true, valid = errors == 0, nodes, validators, total, errors, bySeverity, truncated = issues.Count < total, issues };
        }
    }
}
