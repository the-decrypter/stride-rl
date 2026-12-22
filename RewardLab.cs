using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

sealed class Score {
    public readonly int Points, Cost, Evaluations;
    public Score(int points,int cost,int evaluations) { Points=points; Cost=cost; Evaluations=evaluations; }
    public bool Better(Score other) { return other==null || Points>other.Points; }
}

interface Experiment {
    int Length { get; }
    int Choices { get; }
    Score Try(byte[] actions);
}

sealed class Survey : Experiment {
    public const long WorldWidth = 1000000000000L, WorldHeight = 100000000000L;
    public const int Size = 25, Center = 12, Start = Center*Size+Center;
    const int MaxMoves = 768;
    public readonly long OriginX, OriginY;
    readonly bool[] walls = new bool[Size*Size];
    public readonly int Target;
    public int Length { get { return MaxMoves; } }
    public int Choices { get { return 4; } }
    public Survey(int seed) {
        var rng = new Random(seed);
        OriginX=(long)(rng.NextDouble()*(WorldWidth-Size));
        OriginY=(long)(rng.NextDouble()*(WorldHeight-Size));
        for(int i=0;i<walls.Length;i++) walls[i]=rng.NextDouble()<.20;
        walls[Start]=false;
        var available=new List<int>{Start};
        var seen=new bool[walls.Length]; seen[Start]=true;
        for(int i=0;i<available.Count;i++) for(int a=0;a<4;a++) {
            int n=Move(available[i],a);
            if(!seen[n]) { seen[n]=true; available.Add(n); }
        }
        if(available.Count<40) {
            Array.Clear(walls,0,walls.Length);
            available.Clear();
            for(int i=0;i<walls.Length;i++) available.Add(i);
        }
        var distant=available.FindAll(delegate(int p) {
            return Math.Abs(p%Size-Center)+Math.Abs(p/Size-Center)>=12;
        });
        Target=distant.Count>0 ? distant[rng.Next(distant.Count)] : available[available.Count-1];
    }
    public bool Wall(int position) { return walls[position]; }
    public int Move(int position,int action) {
        int x=position%Size+(action==1 ? 1 : action==3 ? -1 : 0);
        int y=position/Size+(action==2 ? 1 : action==0 ? -1 : 0);
        if(x<0 || y<0 || x>=Size || y>=Size || walls[y*Size+x]) return position;
        return y*Size+x;
    }
    public Score Try(byte[] actions) {
        int position=Start, blocked=0;
        for(int i=0;i<actions.Length;i++) {
            int next=Move(position,actions[i]);
            if(next==position) blocked++;
            position=next;
            if(position==Target) return new Score(100000-32*(i+1)-blocked, i+1, i+1);
        }
        return new Score(-blocked,actions.Length,actions.Length);
    }
}

sealed class Schedule : Experiment {
    public readonly int[] Jobs;
    public readonly int Workers;
    public int Length { get { return Jobs.Length; } }
    public int Choices { get { return Workers; } }
    public Schedule(int[] jobs,int workers) { Jobs=(int[])jobs.Clone(); Workers=workers; }
    public Score Try(byte[] actions) {
        // Fixed upper bound of eight workers keeps each trial allocation-free.
        int a=0,b=0,c=0,d=0,e=0,f=0,g=0,h=0;
        for(int i=0;i<Jobs.Length;i++) switch(actions[i]) {
            case 0:a+=Jobs[i];break; case 1:b+=Jobs[i];break; case 2:c+=Jobs[i];break; case 3:d+=Jobs[i];break;
            case 4:e+=Jobs[i];break; case 5:f+=Jobs[i];break; case 6:g+=Jobs[i];break; case 7:h+=Jobs[i];break;
        }
        int end=Math.Max(Math.Max(Math.Max(a,b),Math.Max(c,d)),Math.Max(Math.Max(e,f),Math.Max(g,h)));
        return new Score(-end,0,Jobs.Length);
    }
    public string Describe(byte[] decisions) {
        var text=new System.Text.StringBuilder();
        for(int w=0;w<Workers;w++) {
            var work=new List<string>(); int sum=0;
            for(int i=0;i<Jobs.Length;i++) if(decisions[i]==w) {
                work.Add(string.Format("#{0} ({1})",i+1,Jobs[i])); sum+=Jobs[i];
            }
            text.AppendLine(string.Format("Worker {0} · {1} units · {2}",w+1,sum,string.Join(", ",work)));
        }
        return text.ToString();
    }
}

sealed class Discovery {
    public readonly Score Score;
    public readonly byte[] Candidate;
    public Discovery(Score score,byte[] candidate) { Score=score; Candidate=(byte[])candidate.Clone(); }
}

// Optimizes opaque action sequences using only scores returned by the environment.
sealed class Search {
    readonly Experiment task;
    readonly int seed;
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    readonly ManualResetEventSlim active = new ManualResetEventSlim(true);
    readonly object publishLock = new object();
    volatile Discovery best;
    volatile Discovery latest;
    volatile Discovery firstSuccess;
    long trials, decisions;
    public Discovery Best { get { return best; } }
    public Discovery Latest { get { return latest; } }
    public Discovery FirstSuccess { get { return firstSuccess; } }
    public long Trials { get { return Interlocked.Read(ref trials); } }
    public long Decisions { get { return Interlocked.Read(ref decisions); } }
    public Search(Experiment task,int seed) { this.task=task; this.seed=seed; }
    public void Start(int workers) {
        for(int i=0;i<workers;i++) {
            int stream=i;
            Task.Factory.StartNew(delegate {
                try { Learn(new Random(unchecked(seed+stream*7919)),long.MaxValue); }
                catch(OperationCanceledException) {}
            }, CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }
    }
    public void Pause(bool paused) { if(paused) active.Reset(); else active.Set(); }
    public void Stop() { stop.Cancel(); }
    void Publish(Score score,byte[] candidate) {
        if(best!=null && !score.Better(best.Score)) return;
        lock(publishLock) if(best==null || score.Better(best.Score)) {
            best=new Discovery(score,candidate);
            if(score.Points>0 && firstSuccess==null) firstSuccess=best;
        }
    }
    void Learn(Random random,long iterations) {
        var candidate=new byte[task.Length];
        var parent=new byte[candidate.Length];
        Score local=null;
        long evaluations=0;
        for(long trial=0;trial<iterations;trial++) {
            if((trial&127)==0) active.Wait(stop.Token);
            Discovery champion=best;
            // Independent exploration continues alongside reward-selected mutations.
            if(local==null || (trial&7)==0) {
                for(int i=0;i<candidate.Length;i++) candidate[i]=(byte)random.Next(task.Choices);
            } else {
                bool global=(trial&15)==1 && champion!=null;
                Buffer.BlockCopy(global ? champion.Candidate : parent,0,candidate,0,candidate.Length);
                int changes=1+random.Next((trial&7)<6 ? 5 : Math.Max(6,candidate.Length/6));
                for(int j=0;j<changes;j++) candidate[random.Next(candidate.Length)]=(byte)random.Next(task.Choices);
            }
            Score score=task.Try(candidate);
            evaluations+=score.Evaluations;
            if ((trial&255)==0) latest=new Discovery(score,candidate);
            Publish(score,candidate);
            if(score.Better(local) || (trial&1023)==0) {
                local=score;
                Buffer.BlockCopy(candidate,0,parent,0,candidate.Length);
            }
            if((trial&127)==127 || trial==iterations-1) {
                Interlocked.Add(ref trials,(trial&127)+1);
                Interlocked.Add(ref decisions,evaluations);
                evaluations=0;
            }
        }
    }
    public void RunTest(int count) { Learn(new Random(seed),count); }
}
