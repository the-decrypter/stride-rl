using System;
using System.IO;

static class Evaluation {
    static int Wins(float[] weights,float range,bool fullCourse) {
        var policy = new Policy(new Random(0));
        Array.Copy(weights,policy.Weights,weights.Length);
        var random = new Random(9107);
        var arena = new Arena(false);
        var input = new float[Policy.Inputs];
        var hidden = new float[Policy.Hidden];
        var output = new float[5];
        int wins = 0;
        for (int episode = 0; episode < (fullCourse ? 5 : 50); episode++) {
            arena.Reset(random,range,fullCourse);
            arena.EnsureSpawn();
            for (int step = 0; step < (fullCourse ? 4000 : Math.Max(150,range*8)); step++) {
                arena.Observe(input,0);
                policy.Forward(input,0,hidden,output);
                int action = 0;
                if (fullCourse) action = Policy.Sample(output,random);
                else for (int a = 1; a < Policy.Actions; a++) if (output[a] > output[action]) action = a;
                bool reached;
                arena.Step(action,out reached);
                if (reached) { wins++; break; }
            }
        }
        return wins;
    }
    public static int SelfTest(string report) {
        var coach = new Coach(238,false);
        int initial = Wins(coach.Snapshot.Weights,18,false);
        coach.Train(90);
        var result = coach.Snapshot;
        int shortCourse = Wins(result.Weights,18,false);
        int longerCourse = Wins(result.Weights,75,false);
        int fullCourse = Wins(result.Weights,0,true);
        var sparseCoach = new Coach(238,true);
        sparseCoach.Train(100);
        int sparse = Wins(sparseCoach.Snapshot.Weights,18,false);
        string summary = string.Format("Fresh: {0}/50, trained: {1}/50, longer routes: {2}/50, full arena (sampled policy): {3}/5, goal-only: {4}/50. {5:N0} steps in {6:F2} s.",
            initial,shortCourse,longerCourse,fullCourse,sparse,result.Steps,result.Seconds);
        if (report != null) File.WriteAllText(report,summary);
        return shortCourse >= 40 && shortCourse >= initial+20 && longerCourse >= 30 && sparse >= 30 && fullCourse >= 3 ? 0 : 1;
    }
}
