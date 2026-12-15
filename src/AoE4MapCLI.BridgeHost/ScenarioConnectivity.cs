using System;
using System.Collections.Generic;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class ScenarioCommands
    {
        private object InspectRouteConnectivity(object scene, string query, string at)
        {
            string[] parts = at.Split(';');
            if (parts.Length != 4 || at.Length > 512)
                throw new ArgumentException("Expected --at=startX,startZ;endX,endZ;minX,minZ;maxX,maxZ.");
            var from = ParseHeightPoint(parts[0]);
            var to = ParseHeightPoint(parts[1]);
            var min = ParseHeightPoint(parts[2]);
            var max = ParseHeightPoint(parts[3]);
            if (min.x >= max.x || min.z >= max.z) throw new ArgumentException("Invalid search rectangle: min must precede max on both axes.");
            if (from.x < min.x || from.x > max.x || from.z < min.z || from.z > max.z ||
                to.x < min.x || to.x > max.x || to.z < min.z || to.z > max.z)
                throw new ArgumentException("Route endpoints must be inside the search rectangle.");
            object canvas = ImpassCanvas(scene), pass = ResolvePassType(query);
            (int x, int y) Cell(float x, float z)
            {
                var coordinates = ImpassCell(canvas, x, z);
                return (checked((int)(uint)coordinates[2]), checked((int)(uint)coordinates[3]));
            }
            var a = Cell(min.x, min.z);
            var b = Cell(max.x, max.z);
            int left = Math.Min(a.x, b.x), top = Math.Min(a.y, b.y);
            int width = Math.Abs(a.x - b.x) + 1, height = Math.Abs(a.y - b.y) + 1;
            if ((long)width * height > 20000) throw new ArgumentException("Search rectangle exceeds 20000 impass cells.");
            int Index((int x, int y) cell) => (cell.y - top) * width + cell.x - left;
            int first = Index(Cell(from.x, from.z)), last = Index(Cell(to.x, to.z));
            var parent = new int[width * height];
            var state = new byte[parent.Length]; // 0 = unread, 1 = open, 2 = blocked
            int openCells = 0, blockedCells = 0;
            bool IsOpen(int i)
            {
                if (state[i] == 0)
                {
                    if (ReadImpass(scene, canvas, pass, (uint)(left + i % width), (uint)(top + i / width)))
                    { state[i] = 2; blockedCells++; }
                    else { state[i] = 1; openCells++; }
                }
                return state[i] == 1;
            }
            bool startOpen = IsOpen(first), endOpen = IsOpen(last);
            var frontier = new Queue<int>();
            if (startOpen && endOpen) { parent[first] = -1; frontier.Enqueue(first); }
            int expanded = 0;
            void Visit(int next, int previous)
            {
                if (parent[next] != 0 || !IsOpen(next)) return;
                parent[next] = previous + 1;
                frontier.Enqueue(next);
            }
            while (frontier.Count > 0 && parent[last] == 0)
            {
                int point = frontier.Dequeue(), col = point % width, row = point / width;
                expanded++;
                if (col > 0) Visit(point - 1, point);
                if (col + 1 < width) Visit(point + 1, point);
                if (row > 0) Visit(point - width, point);
                if (row + 1 < height) Visit(point + width, point);
            }
            var path = new List<int>();
            if (parent[last] != 0)
            {
                for (int i = last; i >= 0; i = parent[i] == -1 ? -1 : parent[i] - 1) path.Add(i);
                path.Reverse();
            }
            // Output only endpoints and turns to bound the JSON response in open areas.
            var turns = new List<object>();
            var world = canvas.GetType().GetMethod("CellToWorld");
            for (int i = 0; i < path.Count; i++)
            {
                int cell = path[i];
                if (i != 0 && i + 1 < path.Count && cell - path[i - 1] == path[i + 1] - cell) continue;
                uint col = (uint)(left + cell % width), row = (uint)(top + cell / width);
                var args = new object[] { col, row, 0f, 0f };
                if (!(bool)world.Invoke(canvas, args)) throw new InvalidOperationException("Route cell is outside the canvas.");
                turns.Add(new { cellX = col, cellY = row, x = (float)args[2], z = (float)args[3] });
            }
            string reason = !startOpen && !endOpen ? "both_endpoints_blocked" : !startOpen ? "start_blocked" : !endOpen ? "end_blocked" :
                path.Count == 0 ? "no_path_in_region" : "connected";
            return new { ok = true, passType = Get(pass, "Name"), method = "editor-impass-grid-4-neighbor", gameplayVerified = false,
                bounds = new { minX = min.x, minZ = min.z, maxX = max.x, maxZ = max.z, cellWidth = width, cellHeight = height },
                start = new { x = from.x, z = from.z, blocked = !startOpen }, end = new { x = to.x, z = to.z, blocked = !endOpen },
                connected = path.Count != 0, reason, sampledCells = openCells + blockedCells, blockedCells, expandedCells = expanded,
                pathSteps = path.Count == 0 ? (int?)null : path.Count - 1, route = turns };
        }
    }
}
