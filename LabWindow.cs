using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

sealed class SurveyView : Control {
    public Survey World;
    public Discovery Best, Sample;
    public bool Global;
    int frame, position;
    Discovery replay;
    public SurveyView() { DoubleBuffered=true; Dock=DockStyle.Fill; }
    public void Advance() {
        if(World==null) return;
        Discovery choice=Best!=null && Best.Score.Points>0 ? Best : Sample;
        if(choice!=null && (replay==null || frame>=replay.Score.Evaluations || choice!=replay && choice==Best)) {
            replay=choice; frame=0; position=Survey.Start;
        }
        if(replay!=null)
            for(int i=0;i<4 && frame<replay.Score.Evaluations;i++)
                position=World.Move(position,replay.Candidate[frame++]);
        Invalidate();
    }
    public void Reset() { replay=null; Best=null; Sample=null; frame=0; position=Survey.Start; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e) {
        var graphics=e.Graphics;
        graphics.Clear(Color.FromArgb(12,21,34));
        if(World==null) return;
        if(Global) { DrawWorld(graphics); return; }
        int tile=Math.Min((Width-24)/Survey.Size,(Height-44)/Survey.Size);
        if(tile<4) return;
        int left=(Width-tile*Survey.Size)/2, top=(Height-tile*Survey.Size)/2;
        using(var brush=new SolidBrush(Color.Black)) {
            for(int i=0;i<Survey.Size*Survey.Size;i++) {
                brush.Color=World.Wall(i) ? Color.FromArgb(54,68,88) : Color.FromArgb(21,38,58);
                graphics.FillRectangle(brush,left+i%Survey.Size*tile,top+i/Survey.Size*tile,tile-1,tile-1);
            }
        }
        if(replay!=null) {
            int current=Survey.Start;
            using(var pen=new Pen(Color.FromArgb(160,78,171,236),Math.Max(1,tile/5f))) {
                for(int i=0;i<frame;i++) {
                    int next=World.Move(current,replay.Candidate[i]);
                    graphics.DrawLine(pen,Center(current,left,top,tile),Center(next,left,top,tile));
                    current=next;
                }
            }
        }
        Dot(graphics,Brushes.LightSkyBlue,Center(Survey.Start,left,top,tile),tile/5f);
        Dot(graphics,Brushes.SpringGreen,Center(World.Target,left,top,tile),tile/3f);
        Dot(graphics,Brushes.Gold,Center(position,left,top,tile),tile/3f);
    }
    void DrawWorld(Graphics g) {
        var box=new Rectangle(25,42,Math.Max(1,Width-50),Math.Max(1,Height-90));
        using(var fill=new SolidBrush(Color.FromArgb(22,42,63))) g.FillRectangle(fill,box);
        g.DrawRectangle(Pens.SlateGray,box);
        float x=box.Left+(float)((double)World.OriginX/Survey.WorldWidth*box.Width);
        float y=box.Top+(float)((double)World.OriginY/Survey.WorldHeight*box.Height);
        Dot(g,Brushes.Gold,new PointF(x,y),7);
        g.DrawString("Global overview · the marker locates the active 25 × 25 sector",Font,Brushes.WhiteSmoke,25,12);
        g.DrawString(string.Format("Sector origin  {0:N0}, {1:N0}",World.OriginX,World.OriginY),Font,Brushes.WhiteSmoke,25,box.Bottom+12);
    }
    static PointF Center(int cell,int left,int top,int tile) {
        return new PointF(left+(cell%Survey.Size+.5f)*tile,top+(cell/Survey.Size+.5f)*tile);
    }
    static void Dot(Graphics g,Brush brush,PointF center,float radius) {
        g.FillEllipse(brush,center.X-radius,center.Y-radius,radius*2,radius*2);
    }
}

sealed class LabWindow : Form {
    readonly System.Windows.Forms.Timer tick=new System.Windows.Forms.Timer { Interval=90 };
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly Process process=Process.GetCurrentProcess();
    readonly SurveyView map=new SurveyView();
    readonly RichTextBox scheduleOutput=new RichTextBox { Dock=DockStyle.Fill, ReadOnly=true, BorderStyle=BorderStyle.None, BackColor=Color.FromArgb(12,21,34), ForeColor=Color.WhiteSmoke };
    readonly TextBox jobs=new TextBox { Width=365,Text="14, 21, 7, 19, 13, 25, 11, 17, 29, 8, 37, 12" };
    readonly NumericUpDown teams=new NumericUpDown { Minimum=2,Maximum=8,Value=4,Width=56 };
    readonly NumericUpDown cores=new NumericUpDown { Minimum=1,Maximum=Math.Max(1,Environment.ProcessorCount),Value=Math.Max(1,Environment.ProcessorCount-1),Width=56 };
    readonly Label summary=new Label { Dock=DockStyle.Top,Height=49,Padding=new Padding(12,4,8,0) };
    readonly Label hint=new Label { Dock=DockStyle.Bottom,Height=38,Padding=new Padding(12,5,8,0) };
    readonly Panel stage=new Panel { Dock=DockStyle.Fill };
    readonly Panel chatPanel=new Panel { Dock=DockStyle.Right,Width=285,Visible=false,Padding=new Padding(6) };
    readonly RichTextBox transcript=new RichTextBox { Dock=DockStyle.Fill,ReadOnly=true,BackColor=Color.FromArgb(22,39,59),ForeColor=Color.WhiteSmoke };
    readonly TextBox message=new TextBox { Dock=DockStyle.Bottom };
    readonly TextBox model=new TextBox { Dock=DockStyle.Top };
    Search search;
    Experiment task;
    Discovery displayedSchedule;
    bool paused;
    int selectedWorkers;
    long lastTrials;
    double lastClock, cpuTime, cpuPercent, trialRate;
    LabWindow() {
        Text="STRIDE RL 4 | Reward Lab";
        Size=new Size(1060,810); MinimumSize=new Size(760,650);
        StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10);
        BackColor=Color.FromArgb(18,30,46); ForeColor=Color.WhiteSmoke;
        var outer=new Panel { Dock=DockStyle.Fill };
        var controls=new FlowLayoutPanel { Dock=DockStyle.Top,Height=84,Padding=new Padding(9),AutoScroll=true };
        Add(controls,"New survey",delegate { Start(new Survey(Guid.NewGuid().GetHashCode())); });
        Add(controls,"Sector / world",delegate { map.Global=!map.Global; map.Invalidate(); });
        Add(controls,"Pause / resume",delegate { paused=!paused; search.Pause(paused); });
        controls.Controls.Add(new Label { Text="CPU workers",AutoSize=true,Margin=new Padding(9,7,3,0) });
        controls.Controls.Add(cores);
        var resizeWorkers=Add(controls,"Apply workers",delegate { Start(task); });
        controls.SetFlowBreak(resizeWorkers,true);
        controls.Controls.Add(jobs);
        controls.Controls.Add(teams);
        Add(controls,"Optimize schedule",delegate { StartSchedule(); });
        Add(controls,"Copy schedule",delegate { if(task is Schedule && search.Best!=null) Clipboard.SetText(((Schedule)task).Describe(search.Best.Candidate)); });
        Add(controls,"Chat",delegate { chatPanel.Visible=!chatPanel.Visible; if(chatPanel.Visible) message.Focus(); });
        outer.Controls.Add(stage); outer.Controls.Add(hint); outer.Controls.Add(summary); outer.Controls.Add(controls);
        stage.Controls.Add(map);stage.Controls.Add(scheduleOutput);
        chatPanel.Controls.Add(transcript);
        chatPanel.Controls.Add(message);
        chatPanel.Controls.Add(model);
        var modelLabel=new Label { Text="Optional local Ollama model",Dock=DockStyle.Top,Height=22 };
        chatPanel.Controls.Add(modelLabel);
        stage.Controls.Add(chatPanel);
        Log("STRIDE","Type status, pause, resume, or help. Press Enter to send.");
        message.KeyDown+=async delegate(object sender,KeyEventArgs args) {
            if(args.KeyCode==Keys.Enter) { args.SuppressKeyPress=true; await Reply(); }
        };
        Controls.Add(outer);
        Start(new Survey(Guid.NewGuid().GetHashCode()));
        tick.Tick+=delegate { RefreshRun(); };
        tick.Start();
        FormClosing+=delegate { tick.Stop(); search.Stop(); };
    }
    static Button Add(FlowLayoutPanel panel,string label,Action callback) {
        var button=new Button { Text=label,AutoSize=true,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(40,60,83) };
        button.Click+=delegate { callback(); };
        panel.Controls.Add(button);
        return button;
    }
    void Start(Experiment experiment) {
        if(search!=null) search.Stop();
        task=experiment; paused=false; lastTrials=0; trialRate=0;
        lastClock=clock.Elapsed.TotalSeconds; cpuTime=process.TotalProcessorTime.TotalSeconds;
        map.World=experiment as Survey; map.Reset();
        map.Visible=map.World!=null; scheduleOutput.Visible=map.World==null;
        displayedSchedule=null; scheduleOutput.Clear();
        selectedWorkers=(int)cores.Value;
        search=new Search(task,Guid.NewGuid().GetHashCode());
        search.Start(selectedWorkers);
    }
    void StartSchedule() {
        string[] inputs=jobs.Text.Split(new[]{',',' ',';'},StringSplitOptions.RemoveEmptyEntries);
        int[] values=new int[inputs.Length];
        if(inputs.Length<2 || inputs.Length>128) { MessageBox.Show(this,"Enter 2 to 128 job durations."); return; }
        for(int i=0;i<inputs.Length;i++)
            if(!int.TryParse(inputs[i],NumberStyles.None,CultureInfo.InvariantCulture,out values[i]) || values[i]<1 || values[i]>1000000) {
                MessageBox.Show(this,"Use whole-number durations between 1 and 1,000,000."); return;
            }
        Start(new Schedule(values,(int)teams.Value));
    }
    void RefreshRun() {
        long trials=search.Trials;
        double now=clock.Elapsed.TotalSeconds, elapsed=now-lastClock;
        if(elapsed>=.55) {
            double cpu=process.TotalProcessorTime.TotalSeconds;
            cpuPercent=100*(cpu-cpuTime)/elapsed/Environment.ProcessorCount;
            trialRate=(trials-lastTrials)/elapsed;
            lastTrials=trials;lastClock=now;cpuTime=cpu;
        }
        Discovery best=search.Best;
        string result=best==null ? "awaiting first trial" : task is Survey ?
            (best.Score.Points>0 ? string.Format("Target found · {0} moves · reward +{1} · first hit took {2} moves",best.Score.Cost,best.Score.Points,
                search.FirstSuccess==null ? best.Score.Cost : search.FirstSuccess.Score.Cost) :
                "Target undiscovered · best reward "+best.Score.Points) : "Best completion time "+(-best.Score.Points);
        summary.Text=string.Format("{0}  ·  {1:N0} trials  ·  {2:N0}/sec  ·  {3:N0} decisions  ·  {4:F0}% of system CPU  ·  {5} workers\r\n{6}",
            paused ? "Paused" : "Running",trials,trialRate,search.Decisions,cpuPercent,selectedWorkers,result);
        var survey=task as Survey;
        if(survey!=null) {
            hint.Text="Gold agent · green target · blue start/trace. The drawing shows sampled trials. The learner receives scores only.";
            map.Best=best; map.Sample=search.Latest;
            if(!paused) map.Advance();
        } else {
            hint.Text="Enter job durations and the number of workers. Smaller completion times earn higher rewards.";
            if(best!=null && best!=displayedSchedule) {
                displayedSchedule=best;
                var problem=(Schedule)task;
                int lower=Math.Max(problem.Jobs.Max(),(problem.Jobs.Sum()+problem.Workers-1)/problem.Workers);
                scheduleOutput.Text=string.Format("Candidate schedule\n\nCompletion time: {0} units\nLower bound: {1} units\n\n{2}",
                    -best.Score.Points,lower,problem.Describe(best.Candidate));
            }
        }
    }
    void Log(string speaker,string text) { transcript.AppendText(speaker+" · "+text+"\r\n\r\n"); transcript.ScrollToCaret(); }
    bool answering;
    async System.Threading.Tasks.Task Reply() {
        string input=message.Text.Trim();
        if(input.Length==0 || answering) return;
        if(input.Length>800) { Log("STRIDE","Keep the message under 800 characters."); return; }
        message.Clear(); Log("You",input);
        string command=input.ToLowerInvariant().TrimEnd('.','?','!');
        if(command=="status") { Log("STRIDE",summary.Text); return; }
        if(command=="pause" || command=="resume") {
            paused=command=="pause";
            search.Pause(paused);
            Log("STRIDE",paused ? "Search paused." : "Search resumed."); return;
        }
        if(command=="help" || model.Text.Trim().Length==0) {
            Log("STRIDE","I can report status or pause and resume the experiment. For open-ended questions about this run, enter an installed Ollama model above.");
            return;
        }
        answering=true;
        try {
            var json=new JavaScriptSerializer();
            using(var client=new WebClient { Encoding=Encoding.UTF8, Proxy=null }) {
                client.Headers[HttpRequestHeader.ContentType]="application/json";
                string experiment=task is Survey ? "reward-only survey" : "job scheduling";
                string body=json.Serialize(new { model=model.Text.Trim(),stream=false,options=new { num_predict=200 },
                    system="Explain the current STRIDE experiment. The optimizer receives a scalar score and runs separately from the chat. Current experiment: "+experiment+". Measured status: "+summary.Text,
                    prompt=input });
                string reply=await client.UploadStringTaskAsync(new Uri("http://127.0.0.1:11434/api/generate"),body);
                var parsed=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(reply);
                if(!IsDisposed) Log("Ollama",Convert.ToString(parsed["response"]));
            }
        } catch(Exception error) { if(!IsDisposed) Log("STRIDE","Ollama request failed. "+error.Message); }
        finally { answering=false; }
    }
    static int SelfTest(string report) {
        int wins=0, shortest=int.MaxValue, improved=0;
        foreach(int seed in new[]{3,19,72,1024,2026}) {
            var world=new Survey(seed);
            var engine=new Search(world,seed+32);
            engine.RunTest(15000);
            if(engine.Best.Score.Points>0 && engine.Trials==15000) {
                wins++;shortest=Math.Min(shortest,engine.Best.Score.Cost);
                if(engine.Best.Score.Cost<engine.FirstSuccess.Score.Cost) improved++;
            }
        }
        var schedule=new Schedule(new[]{10,9,8,7,6,5,4,3,2,1},5);
        var optimizer=new Search(schedule,42);
        optimizer.RunTest(12000);
        int completion=-optimizer.Best.Score.Points;
        if(report!=null) File.WriteAllText(report,string.Format("Reward-only target discoveries: {0}/5. Faster winning sequences after discovery: {1}/5. Shortest winning trial: {2} moves. Scheduling: {3} units, theoretical minimum 11.",wins,improved,shortest,completion));
        return wins==5 && improved>=4 && completion==11 ? 0 : 1;
    }
    [STAThread]
    static int Main(string[] args) {
        if(args.Length>0 && args[0]=="--self-test") return SelfTest(args.Length>1 ? args[1] : null);
        if(args.Length==2 && args[0]=="--benchmark") {
            int workers=Math.Max(1,Environment.ProcessorCount-1);
            var engine=new Search(new Survey(1024),411);
            using(var current=Process.GetCurrentProcess()) {
                TimeSpan initial=current.TotalProcessorTime;
                var timer=Stopwatch.StartNew();
                engine.Start(workers);
                System.Threading.Thread.Sleep(3000);
                engine.Stop();
                double cpu=(current.TotalProcessorTime-initial).TotalSeconds;
                double seconds=timer.Elapsed.TotalSeconds;
                File.WriteAllText(args[1],string.Format("{0} workers, {1:N0} trials, {2:N0} decisions, {3:F1}% system CPU, {4:F1} MiB working set, {5:F2} seconds.",
                    workers,engine.Trials,engine.Decisions,100*cpu/(seconds*Environment.ProcessorCount),current.WorkingSet64/1048576.0,seconds));
            }
            return engine.Trials>0 ? 0 : 1;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new LabWindow());
        return 0;
    }
}
