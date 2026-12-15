using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        internal const string StartBlueprint = "starting_position_shared_territory";

        private static bool IsStart(object entity) =>
            String.Equals((string)Get(entity, "Blueprint"), StartBlueprint, StringComparison.OrdinalIgnoreCase);

        private IEnumerable<object> PlayerStarts(object scene, int id) =>
            MapEntities(scene).Where(entity => IsStart(entity) && Convert.ToInt32(Get(entity, "PlayerID")) == id);

        private object FindStart(object scene, int id)
        {
            var matches = PlayerStarts(scene, id).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException($"Player {id - 999} needs exactly one supported start marker; found {matches.Length}.");
            return matches[0];
        }

        private static object RequireWritableParent(object entity)
        {
            var layer = Get(entity, "Parent");
            if (layer == null || (bool)Get(entity, "IsReadOnly") || (bool)Get(entity, "IsLocked") ||
                (bool)Get(layer, "IsReadOnly") || (bool)Get(layer, "IsLocked"))
                throw new InvalidOperationException("Entity or its layer is locked or read-only.");
            return layer;
        }

        private void MarkEntityLayerModified(object scene, object layer)
        {
            Set(layer, "IsModified", true);
            if ((bool)Get(layer, "IsDefaultLayer")) Set(scene, "IsModified", true);
        }

        private Change PrepareCreateStart(object scene, EditPlan.CreateStartEdit op, int id,
            ILookup<string, CatalogEntry> catalog, HashSet<string> addedLayers)
        {
            if (PlayerStarts(scene, id).Any()) throw new ArgumentException("Player already has a supported start marker: " + op.PlayerId);
            var placement = PreparePlaceEntity(scene, new EditPlan.PlaceEntityEdit(StartBlueprint, op.Layer, op.PlayerId, op.X, op.Z), catalog, addedLayers);
            float y = LandHeight(scene, op.X, op.Z);
            return new Change {
                Preview = new { op = "createPlayerStart", playerId = op.PlayerId, layer = op.Layer, position = new { x = op.X, y, z = op.Z } },
                Write = placement.Write,
                Verify = reopened => { placement.Verify(reopened); FindStart(reopened, id); }
            };
        }

        private Change PrepareDeleteStart(object scene, EditPlan.DeleteStartEdit op, int id)
        {
            object marker = FindStart(scene, id);
            object parent = RequireWritableParent(marker);
            return new Change {
                Preview = new { op = "deletePlayerStart", playerId = op.PlayerId, layer = Get(parent, "Name"), before = PositionSummary(marker) },
                Write = () => {
                    ((IList)Get(parent, "Children")).Remove(marker);
                    MarkEntityLayerModified(scene, parent);
                },
                Verify = reopened => {
                    if (PlayerStarts(reopened, id).Any()) throw new IOException("Deleted start marker remained for player " + op.PlayerId);
                    if (!PlayerItems(reopened).Any(player => Convert.ToInt32(Get(player, "PlayerID")) == id))
                        throw new IOException("Deleting a marker removed its player slot: " + op.PlayerId);
                }
            };
        }

        private Change PrepareMoveStart(object scene, EditPlan.StartEdit op, int id)
        {
            object marker = FindStart(scene, id);
            object parent = RequireWritableParent(marker);
            float y = LandHeight(scene, op.X, op.Z);
            return new Change {
                Preview = new { op = "setPlayerStart", playerId = op.PlayerId,
                    before = PositionSummary(marker), after = new { x = op.X, y, z = op.Z } },
                Write = () => {
                    Set(marker, "Position", Activator.CreateInstance(TypeOf("Essence.Editor.Bridge.Interop.Vector3fProxy"), op.X, y, op.Z));
                    MarkEntityLayerModified(scene, parent);
                },
                Verify = reopened => {
                    object position = Get(FindStart(reopened, id), "Position");
                    if (!Near(position, "X", op.X) || !Near(position, "Y", y) || !Near(position, "Z", op.Z))
                        throw new IOException("Start position did not persist for player " + op.PlayerId);
                }
            };
        }
    }
}
