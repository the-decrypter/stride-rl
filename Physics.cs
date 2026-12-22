using System;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;

// Continuous position and velocity, discrete motor commands, a fixed physics step.
sealed class Arena {
    public const int Width = 400, Depth = 250;
    public const float DT = .12f, Radius = .42f, TargetRadius = 1.3f;
    public float X, Z, VX, VZ, GX, GZ;
    public float RollX, RollZ;
    public int Steps;
    public readonly bool Sparse;
    public Arena(bool sparse) { Sparse = sparse; }
    public void Reset(Random random, float range, bool evaluation) {
        if (evaluation) {
            X = 24; Z = 20; GX = 374; GZ = 227;
        } else {
            GX = 4 + (float)random.NextDouble() * (Width - 8);
            GZ = 4 + (float)random.NextDouble() * (Depth - 8);
            double angle = random.NextDouble() * 2 * Math.PI;
            float distance = 3 + (float)random.NextDouble() * (range - 3);
            X = Clamp(GX + distance * (float)Math.Cos(angle),1,Width-1);
            Z = Clamp(GZ + distance * (float)Math.Sin(angle),1,Depth-1);
            if (Distance < 2) X = Clamp(GX + (GX < Width/2 ? 3 : -3),1,Width-1);
        }
        VX = VZ = RollX = RollZ = 0; Steps = 0;
    }
    public float Distance {
        get { float dx = GX-X, dz = GZ-Z; return (float)Math.Sqrt(dx*dx+dz*dz); }
    }
    static float Clamp(float value, float min, float max) { return Math.Max(min,Math.Min(max,value)); }
    public static bool Barrier(int x, int z) {
        if (x < 0 || z < 0 || x >= Width || z >= Depth) return true;
        int bx = x % 37, bz = z % 29;
        return bx >= 16 && bx < 19 && bz >= 11 && bz < 15;
    }
    static bool Blocked(float x, float z) {
        return Barrier((int)Math.Floor(x-Radius),(int)Math.Floor(z-Radius)) ||
               Barrier((int)Math.Floor(x+Radius),(int)Math.Floor(z-Radius)) ||
               Barrier((int)Math.Floor(x-Radius),(int)Math.Floor(z+Radius)) ||
               Barrier((int)Math.Floor(x+Radius),(int)Math.Floor(z+Radius));
    }
    public void Observe(float[] input, int offset) {
        float dx = GX-X, dz = GZ-Z;
        float distance = (float)Math.Sqrt(dx*dx+dz*dz);
        float scale = Math.Max(distance,1);
        input[offset] = dx/scale; input[offset+1] = dz/scale;
        input[offset+2] = Math.Min(distance/25,1);
        input[offset+3] = VX/7; input[offset+4] = VZ/7;
        for (int a = 0; a < 4; a++) {
            float dirX = a == 1 ? 1 : a == 3 ? -1 : 0;
            float dirZ = a == 2 ? 1 : a == 0 ? -1 : 0;
            int clear = 0;
            while (clear < 6 && !Blocked(X+dirX*(clear+1),Z+dirZ*(clear+1))) clear++;
            input[offset+5+a] = 1-clear/6f;
        }
    }
    public float Step(int action, out bool reached) {
        float before = Distance, previousX = X, previousZ = Z;
        VX = .87f*VX + (action == 1 ? 1 : action == 3 ? -1 : 0);
        VZ = .87f*VZ + (action == 2 ? 1 : action == 0 ? -1 : 0);
        float nx = X+VX*DT, nz = Z+VZ*DT;
        if (!Blocked(nx,Z)) X = nx; else VX *= -.2f;
        if (!Blocked(X,nz)) Z = nz; else VZ *= -.2f;
        RollX += (Z-previousZ)/Radius; RollZ -= (X-previousX)/Radius;
        float after = Distance;
        Steps++;
        reached = after < TargetRadius;
        return (reached ? 10 : 0) + (Sparse ? 0 : .40f*(before-after)-.012f);
    }
    public void EnsureSpawn() {
        while (Blocked(GX,GZ)) GX += .5f;
        while (Blocked(X,Z)) X += .5f;
    }
}

sealed class Policy {
    public const int Inputs = 9, Hidden = 24, Actions = 4;
    const int Output = 5, LayerSize = Hidden*(Inputs+1);
    public readonly float[] Weights = new float[LayerSize+Output*(Hidden+1)];
    readonly float[] firstMoment = new float[LayerSize+Output*(Hidden+1)];
    readonly float[] secondMoment = new float[LayerSize+Output*(Hidden+1)];
    int updates;
    public Policy(Random random) {
        for (int i = 0; i < Weights.Length; i++) Weights[i] = ((float)random.NextDouble()-.5f)*.55f;
    }
    public void Forward(float[] inputs, int index, float[] hidden, float[] outputs) {
        for (int h = 0; h < Hidden; h++) {
            int start = h*(Inputs+1);
            float sum = Weights[start+Inputs];
            for (int i = 0; i < Inputs; i++) sum += Weights[start+i]*inputs[index+i];
            hidden[h] = sum/(1+Math.Abs(sum));
        }
        for (int o = 0; o < Output; o++) {
            int start = LayerSize+o*(Hidden+1);
            float sum = Weights[start+Hidden];
            for (int h = 0; h < Hidden; h++) sum += Weights[start+h]*hidden[h];
            outputs[o] = sum;
        }
        float max = Math.Max(Math.Max(outputs[0],outputs[1]),Math.Max(outputs[2],outputs[3])), total = 0;
        for (int a = 0; a < Actions; a++) { outputs[a] = (float)Math.Exp(outputs[a]-max); total += outputs[a]; }
        for (int a = 0; a < Actions; a++) outputs[a] /= total;
    }
    public static int Sample(float[] probabilities, Random random) {
        double draw = random.NextDouble();
        int action = 0;
        while (action < Actions-1 && draw > probabilities[action]) draw -= probabilities[action++];
        return action;
    }
    public void Gradient(float[] inputs,int index,float[] hidden,float[] outputGradient,float[] grad) {
        for (int o = 0; o < Output; o++) {
            int start = LayerSize+o*(Hidden+1);
            for (int h = 0; h < Hidden; h++) grad[start+h] += outputGradient[o]*hidden[h];
            grad[start+Hidden] += outputGradient[o];
        }
        for (int h = 0; h < Hidden; h++) {
            float delta = 0;
            for (int o = 0; o < Output; o++) delta += outputGradient[o]*Weights[LayerSize+o*(Hidden+1)+h];
            float slope = 1-Math.Abs(hidden[h]);
            delta *= slope*slope;
            int start = h*(Inputs+1);
            for (int i = 0; i < Inputs; i++) grad[start+i] += delta*inputs[index+i];
            grad[start+Inputs] += delta;
        }
    }
    public void Ascend(float[] gradient,int batch) {
        updates++;
        float lr = .0013f*(float)(Math.Sqrt(1-Math.Pow(.999,updates))/(1-Math.Pow(.9,updates)));
        for (int i = 0; i < Weights.Length; i++) {
            float g = Math.Max(-.5f,Math.Min(.5f,gradient[i]/batch));
            firstMoment[i] = .9f*firstMoment[i]+.1f*g;
            secondMoment[i] = .999f*secondMoment[i]+.001f*g*g;
            Weights[i] += lr*firstMoment[i]/((float)Math.Sqrt(secondMoment[i])+1e-7f);
        }
    }
}

sealed class RunStats {
    public readonly float[] Weights;
    public readonly long Steps;
    public readonly int Episodes, Wins, RecentWins, RecentEpisodes;
    public readonly float Range;
    public readonly double Seconds;
    public RunStats(float[] weights,long steps,int episodes,int wins,int recentWins,int recentEpisodes,float range,double seconds) {
        Weights = weights; Steps = steps; Episodes = episodes; Wins = wins;
        RecentWins = recentWins; RecentEpisodes = recentEpisodes; Range = range; Seconds = seconds;
    }
}

sealed class Coach {
    const int Batch = 1024, Mini = 128;
    readonly Random random;
    readonly Policy policy;
    readonly Arena arena;
    readonly CancellationTokenSource cancel = new CancellationTokenSource();
    readonly ManualResetEventSlim gate = new ManualResetEventSlim(true);
    readonly Stopwatch clock = new Stopwatch();
    readonly bool[] recent = new bool[100];
    int recentWins, episodes, wins;
    long decisions;
    float range = 8;
    volatile RunStats snapshot;
    public RunStats Snapshot { get { return snapshot; } }
    public Coach(int seed,bool sparse, float[] initial = null) {
        random = new Random(seed); policy = new Policy(random); arena = new Arena(sparse);
        if (initial != null) Array.Copy(initial,policy.Weights,initial.Length);
        Publish();
    }
    void Publish() {
        snapshot = new RunStats((float[])policy.Weights.Clone(),decisions,episodes,wins,recentWins,Math.Min(episodes,recent.Length),range,clock.Elapsed.TotalSeconds);
    }
    public void Start() { Task.Factory.StartNew(delegate { try { Train(int.MaxValue); } catch (OperationCanceledException) { } },
        CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default); }
    public void Stop() { cancel.Cancel(); }
    public void Pause(bool paused) { if (paused) gate.Reset(); else gate.Set(); }
    void Reset() { arena.Reset(random,range,false); arena.EnsureSpawn(); }
    public void Train(int batches) {
        var inputs = new float[Batch*Policy.Inputs];
        var rewards = new float[Batch];
        var values = new float[Batch];
        var oldProb = new float[Batch];
        var advantage = new float[Batch];
        var returns = new float[Batch];
        var actions = new int[Batch];
        var order = new int[Batch];
        var done = new bool[Batch];
        var hidden = new float[Policy.Hidden];
        var output = new float[5];
        var outputGradient = new float[5];
        var gradient = new float[policy.Weights.Length];
        var nextInput = new float[Policy.Inputs];
        Reset();
        clock.Start();
        for (int iteration = 0; iteration < batches; iteration++) {
            gate.Wait(cancel.Token);
            for (int i = 0; i < Batch; i++) {
                arena.Observe(inputs,i*Policy.Inputs);
                policy.Forward(inputs,i*Policy.Inputs,hidden,output);
                int action = Policy.Sample(output,random);
                actions[i] = action;
                values[i] = output[4];
                oldProb[i] = output[action];
                bool reached;
                rewards[i] = arena.Step(action,out reached);
                done[i] = reached || arena.Steps >= Math.Max(110,range*8);
                if (done[i]) {
                    int slot = episodes%recent.Length;
                    if (recent[slot]) recentWins--;
                    recent[slot] = reached;
                    if (reached) { wins++; recentWins++; }
                    episodes++;
                    if (episodes%100 == 0 && recentWins >= 78) range = Math.Min(405,range*1.30f);
                    Reset();
                }
                order[i] = i;
            }
            arena.Observe(nextInput,0);
            policy.Forward(nextInput,0,hidden,output);
            float nextValue = output[4], gae = 0, mean = 0, square = 0;
            for (int i = Batch-1; i >= 0; i--) {
                float keep = done[i] ? 0 : 1;
                gae = rewards[i]+.992f*keep*nextValue-values[i]+.992f*.95f*keep*gae;
                advantage[i] = gae; returns[i] = gae+values[i]; nextValue = values[i];
                mean += gae; square += gae*gae;
            }
            mean /= Batch;
            float deviation = (float)Math.Sqrt(Math.Max(1e-6f,square/Batch-mean*mean));
            for (int epoch = 0; epoch < 4; epoch++) {
                cancel.Token.ThrowIfCancellationRequested();
                for (int i = Batch-1; i > 0; i--) {
                    int j = random.Next(i+1), temp = order[i]; order[i] = order[j]; order[j] = temp;
                }
                for (int start = 0; start < Batch; start += Mini) {
                    Array.Clear(gradient,0,gradient.Length);
                    for (int j = start; j < start+Mini; j++) {
                        int i = order[j], action = actions[i];
                        policy.Forward(inputs,i*Policy.Inputs,hidden,output);
                        float a = (advantage[i]-mean)/deviation;
                        float ratio = output[action]/Math.Max(oldProb[i],1e-8f);
                        float actor = (a >= 0 && ratio > 1.2f) || (a < 0 && ratio < .8f) ? 0 : a*ratio;
                        float entropy = 0;
                        for (int k = 0; k < 4; k++) entropy -= output[k]*(float)Math.Log(Math.Max(output[k],1e-8f));
                        for (int k = 0; k < 4; k++) {
                            float log = (float)Math.Log(Math.Max(output[k],1e-8f));
                            outputGradient[k] = actor*((k == action ? 1 : 0)-output[k])-.012f*output[k]*(log+entropy);
                        }
                        outputGradient[4] = .45f*Math.Max(-12,Math.Min(12,returns[i]-output[4]));
                        policy.Gradient(inputs,i*Policy.Inputs,hidden,outputGradient,gradient);
                    }
                    policy.Ascend(gradient,Mini);
                }
            }
            decisions += Batch;
            Publish();
        }
        clock.Stop();
    }
}
