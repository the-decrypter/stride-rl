using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

sealed class Maze {
    public const int Width = 400, Height = 250, Count = Width * Height;
    public readonly int Seed, Goal;
    readonly byte[] doors = new byte[Count];

    public Maze(int seed) {
        Seed = seed;
        var random = new Random(seed);
        var visited = new bool[Count];
        var stack = new int[Count];
        int depth = 1;
        visited[0] = true;
        while (depth > 0) {
            int cell = stack[depth - 1], first = random.Next(4);
            int action = -1;
            for (int offset = 0; offset < 4; offset++) {
                int candidate = (first + offset) & 3, next = Neighbor(cell, candidate);
                if (next >= 0 && !visited[next]) { action = candidate; break; }
            }
            if (action < 0) { depth--; continue; }
            int target = Neighbor(cell, action);
            Open(cell, action, target);
            visited[target] = true;
            stack[depth++] = target;
        }
        for (int i = 0; i < Count / 14; i++) {
            int cell = random.Next(Count), action = random.Next(4), next = Neighbor(cell, action);
            if (next >= 0) Open(cell, action, next);
        }
        Goal = random.Next(3 * Height / 4, Height) * Width + random.Next(3 * Width / 4, Width);
    }

    void Open(int cell, int action, int next) {
        doors[cell] |= (byte)(1 << action);
        doors[next] |= (byte)(1 << ((action + 2) & 3));
    }
    public static int Neighbor(int cell, int action) {
        int x = cell % Width, y = cell / Width;
        switch (action) {
            case 0: return y > 0 ? cell - Width : -1;
            case 1: return x < Width - 1 ? cell + 1 : -1;
            case 2: return y < Height - 1 ? cell + Width : -1;
            default: return x > 0 ? cell - 1 : -1;
        }
    }
    public bool HasDoor(int cell, int action) { return (doors[cell] & (1 << action)) != 0; }
    public Step Act(int cell, int action) {
        int next = HasDoor(cell, action) ? Neighbor(cell, action) : cell;
        return new Step(next, next == Goal);
    }
}

struct Step {
    public readonly int Cell;
    public readonly bool Reward;
    public Step(int cell, bool reward) { Cell = cell; Reward = reward; }
}

sealed class TrainingSnapshot {
    public readonly int Cell, Visited, FirstRewardAt;
    public readonly long Actions;
    public readonly int[] Route;
    public readonly int FirstRouteLength;
    public readonly bool Complete;
    public readonly double Seconds;
    public TrainingSnapshot(int cell, int visited, long actions, int firstRewardAt, int[] route, int firstRouteLength, bool complete, double seconds) {
        Cell = cell; Visited = visited; Actions = actions; FirstRewardAt = firstRewardAt;
        Route = route; FirstRouteLength = firstRouteLength; Complete = complete; Seconds = seconds;
    }
}

sealed class Training {
    readonly Func<int,int,Step> act;
    readonly byte[] tried = new byte[Maze.Count], learned = new byte[Maze.Count];
    readonly bool[] seen = new bool[Maze.Count];
    readonly int[] stack = new int[Maze.Count];
    readonly Random random;
    readonly CancellationTokenSource cancellation = new CancellationTokenSource();
    readonly ManualResetEventSlim resume = new ManualResetEventSlim(true);
    volatile TrainingSnapshot snapshot = new TrainingSnapshot(0,1,0,0,null,0,false,0);
    public TrainingSnapshot Snapshot { get { return snapshot; } }

    public Training(Func<int,int,Step> act, int seed) { this.act = act; random = new Random(seed); }
    public void Start() { Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default); }
    public void Pause(bool value) { if (value) resume.Reset(); else resume.Set(); }
    public void Cancel() { cancellation.Cancel(); resume.Set(); }

    void Run() {
        var time = Stopwatch.StartNew();
        int cell = 0, depth = 1, visited = 1, rewardedCell = -1, firstRewardAt = 0, firstRouteLength = 0;
        int[] route = null;
        long actions = 0;
        seen[0] = true;
        while (depth > 0 && !cancellation.IsCancellationRequested) {
            if ((actions & 255) == 0) {
                try { resume.Wait(cancellation.Token); }
                catch (OperationCanceledException) { return; }
                snapshot = new TrainingSnapshot(cell,visited,actions,firstRewardAt,route,firstRouteLength,false,time.Elapsed.TotalSeconds);
            }
            int action = -1, first = random.Next(4);
            for (int offset = 0; offset < 4; offset++) {
                int move = (first + offset) & 3;
                if ((tried[cell] & (1 << move)) == 0) { action = move; break; }
            }
            if (action < 0) {
                depth--;
                if (depth == 0) break;
                int parent = stack[depth - 1];
                for (int move = 0; move < 4; move++)
                    if (Maze.Neighbor(cell,move) == parent) { cell = act(cell,move).Cell; actions++; break; }
                continue;
            }
            tried[cell] |= (byte)(1 << action);
            Step result = act(cell,action);
            actions++;
            if (result.Cell == cell) continue;
            int reverse = (action + 2) & 3;
            learned[cell] |= (byte)(1 << action);
            learned[result.Cell] |= (byte)(1 << reverse);
            tried[result.Cell] |= (byte)(1 << reverse);
            if (result.Reward && rewardedCell < 0) {
                rewardedCell = result.Cell;
                firstRewardAt = visited + (seen[result.Cell] ? 0 : 1);
                route = FindRoute(rewardedCell);
                firstRouteLength = route.Length - 1;
            }
            if (seen[result.Cell]) {
                act(result.Cell,reverse);
                actions++;
                continue;
            }
            cell = result.Cell;
            seen[cell] = true;
            stack[depth++] = cell;
            visited++;
        }
        if (cancellation.IsCancellationRequested) return;
        if (rewardedCell >= 0) route = FindRoute(rewardedCell);
        snapshot = new TrainingSnapshot(cell,visited,actions,firstRewardAt,route,firstRouteLength,true,time.Elapsed.TotalSeconds);
    }

    int[] FindRoute(int goal) {
        var parent = new int[Maze.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = -1;
        var queue = new int[Maze.Count];
        parent[0] = 0;
        int read = 0, write = 1;
        while (read < write && parent[goal] < 0) {
            int cell = queue[read++];
            for (int move = 0; move < 4; move++) {
                if ((learned[cell] & (1 << move)) == 0) continue;
                int next = Maze.Neighbor(cell,move);
                if (parent[next] >= 0) continue;
                parent[next] = cell;
                queue[write++] = next;
            }
        }
        if (parent[goal] < 0) throw new InvalidOperationException("A rewarded tile must have a learned route.");
        var route = new List<int>();
        for (int cell = goal; cell != 0; cell = parent[cell]) route.Add(cell);
        route.Add(0);
        route.Reverse();
        return route.ToArray();
    }
}
