using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

sealed class Agent {
    public readonly double[,] Q = new double[144, 4];
    public readonly int Goal;
    public int Episodes, Wins;
    readonly Random random = new Random(42);
    public Agent(int goal) { Goal = goal; }
    public static bool Wall(int s) {
        int x = s % 12, y = s / 12;
        return (x == 4 && y != 2 && y != 9) || (x == 8 && y != 5 && y != 10);
    }
    public static bool Hazard(int s) { return s == 27 || s == 66 || s == 90 || s == 124; }
    public static int Move(int s, int a) {
        int x = s % 12 + (a == 1 ? 1 : a == 3 ? -1 : 0);
        int y = s / 12 + (a == 2 ? 1 : a == 0 ? -1 : 0);
        int next = x + y * 12;
        return x < 0 || x >= 12 || y < 0 || y >= 12 || Wall(next) ? s : next;
    }
    public int Best(int s) {
        int best = 0;
        for (int a = 1; a < 4; a++) if (Q[s,a] > Q[s,best]) best = a;
        return best;
    }
    public void Reward(int s, int a, double reward) {
        int next = Move(s,a);
        double future = next == Goal ? 0 : Q[next,Best(next)];
        Q[s,a] += 0.2 * (reward + 0.96 * future - Q[s,a]);
    }
    public void Train() {
        double explore = Math.Max(0.05, 0.9 / (1 + Episodes / 180.0));
        int s = 0;
        for (int i = 0; i < 160; i++) {
            int a = random.NextDouble() < explore ? random.Next(4) : Best(s);
            int next = Move(s,a);
            Reward(s, a, next == Goal ? 20 : next == s ? -0.9 : Hazard(next) ? -3 : -0.2);
            s = next;
            if (s == Goal) { Wins++; break; }
        }
        Episodes++;
    }
    public int Evaluate() {
        int s = 0;
        for (int i = 1; i <= 160; i++) {
            s = Move(s,Best(s));
            if (s == Goal) return i;
        }
        return 0;
    }
}

sealed class Grid : Control {
    public Agent Policy;
    public int Cell;
    public Grid() { DoubleBuffered = true; Dock = DockStyle.Fill; }
    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(Color.FromArgb(15,23,35));
        if (Policy == null) return;
        int size = Math.Min(ClientSize.Width - 24, ClientSize.Height - 24) / 12;
        if (size < 5) return;
        int left = (ClientSize.Width - size * 12) / 2, top = (ClientSize.Height - size * 12) / 2;
        using (var brush = new SolidBrush(Color.Black)) {
            for (int s = 0; s < 144; s++) {
                int x = left + s % 12 * size, y = top + s / 12 * size;
                brush.Color = s == Policy.Goal ? Color.Teal : Agent.Hazard(s) ? Color.Maroon :
                    Agent.Wall(s) ? Color.FromArgb(61,72,90) : Color.FromArgb(27,42,63);
                e.Graphics.FillRectangle(brush,x,y,size-2,size-2);
                if (s == Cell) e.Graphics.FillEllipse(Brushes.Gold,x+4,y+4,size-9,size-9);
                else if (s != Policy.Goal && !Agent.Wall(s) && Policy.Episodes > 0)
                    TextRenderer.DrawText(e.Graphics, Directions[Policy.Best(s)], Font,
                        new Rectangle(x,y,size,size),Color.LightSlateGray,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }
    static readonly string[] Directions = { "↑", "→", "↓", "←" };
}

sealed class App : Form {
    readonly Grid grid = new Grid();
    readonly Timer tick = new Timer { Interval = 85 };
    readonly TextBox prompt = new TextBox { Width = 315, Text = "Reach the bottom right" };
    readonly TextBox model = new TextBox { Width = 125 };
    readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(12,4,0,0) };
    readonly FlowLayoutPanel toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 100, Padding = new Padding(8), AutoScroll = true };
    readonly string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StrideRL");
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    Dictionary<string,int> aliases = new Dictionary<string,int>();
    Agent agent;
    int replay, lastCell, lastAction;
    bool training = true, resolving;

    App() {
        Text = "STRIDE RL | Reward Learning Lab";
        Size = new Size(800,720);
        MinimumSize = new Size(700,565);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI",10);
        BackColor = Color.FromArgb(15,23,35);
        ForeColor = Color.WhiteSmoke;
        toolbar.Controls.Add(prompt);
        Button("Set goal", async delegate { await SetGoal(); });
        toolbar.Controls.Add(new Label { Text = "Ollama model (optional)", AutoSize = true, Margin = new Padding(8) });
        toolbar.Controls.Add(model);
        toolbar.SetFlowBreak(model,true);
        Button("Pause / resume", delegate { training = !training; RefreshStatus(); });
        Button("Reward move", delegate { Feedback(3); });
        Button("Penalize move", delegate { Feedback(-3); });
        Button("Reset training", delegate {
            if (MessageBox.Show("Reset the learned policy for this goal?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) {
                agent = new Agent(agent.Goal); ResetReplay(); Save(); RefreshStatus();
            }
        });
        toolbar.Controls.Add(new Label { Text = "Gold agent · Green goal · Red penalty", AutoSize = true, Margin = new Padding(8) });
        Controls.Add(grid);
        Controls.Add(status);
        Controls.Add(toolbar);
        Directory.CreateDirectory(folder);
        try { aliases = json.Deserialize<Dictionary<string,int>>(File.ReadAllText(Path.Combine(folder,"prompts.json"))) ?? aliases; }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        OpenGoal(143);
        tick.Tick += delegate {
            if (!training) return;
            for (int i = 0; i < 16; i++) agent.Train();
            if (grid.Cell == agent.Goal || replay >= 72) ResetReplay();
            lastCell = grid.Cell;
            lastAction = agent.Best(lastCell);
            grid.Cell = Agent.Move(lastCell,lastAction);
            replay++;
            RefreshStatus();
        };
        tick.Start();
        FormClosing += delegate { Save(); };
    }

    void Button(string text, EventHandler handler) {
        var button = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(43,61,85) };
        button.Click += handler;
        toolbar.Controls.Add(button);
    }
    void Feedback(double value) {
        if (replay == 0) return;
        agent.Reward(lastCell,lastAction,value);
        RefreshStatus();
    }
    void ResetReplay() { grid.Policy = agent; grid.Cell = 0; replay = 0; }
    void RefreshStatus() {
        int steps = agent.Evaluate();
        status.Text = string.Format("{0}  |  Goal {1}  |  Episodes {2:N0}  |  Successful episodes {3:N0}\r\nPolicy replay: {4}",
            training ? "Training" : "Paused", Coordinate(agent.Goal), agent.Episodes, agent.Wins,
            steps > 0 ? steps + " moves to goal" : "no route learned yet");
        grid.Invalidate();
    }
    static string Coordinate(int goal) { return (goal % 12 + 1) + ", " + (goal / 12 + 1); }
    static bool Valid(int goal) { return goal > 0 && goal < 144 && !Agent.Wall(goal); }
    static bool Parse(string input, out int goal) {
        string phrase = Regex.Replace(input.Trim().ToLowerInvariant().TrimEnd('.','!'), @"^(reach|go to|move to)\s+(the\s+)?", "");
        goal = phrase == "bottom right" ? 143 : phrase == "bottom left" ? 132 : phrase == "top right" ? 11 : -1;
        Match match = Regex.Match(phrase, @"^(?:tile\s+)?(\d{1,2})\s*,\s*(\d{1,2})$");
        if (match.Success) {
            int x = int.Parse(match.Groups[1].Value), y = int.Parse(match.Groups[2].Value);
            if (x >= 1 && x <= 12 && y >= 1 && y <= 12) goal = x - 1 + (y - 1) * 12;
        }
        return Valid(goal);
    }
    async System.Threading.Tasks.Task SetGoal() {
        if (resolving) return;
        string request = prompt.Text.Trim();
        if (request.Length == 0 || request.Length > 300) { MessageBox.Show("Enter 1 to 300 characters."); return; }
        int goal;
        if (Parse(request,out goal) || (aliases.TryGetValue(request,out goal) && Valid(goal))) { OpenGoal(goal); return; }
        if (model.Text.Trim().Length == 0) {
            MessageBox.Show("Try 'top right' or 'go to 6, 7'. Coordinates run from 1 to 12. You can enter an installed Ollama model to interpret other requests.");
            return;
        }
        resolving = true;
        try {
            using (var client = new WebClient { Encoding = Encoding.UTF8, Proxy = null }) {
                client.Headers[HttpRequestHeader.ContentType] = "application/json";
                string body = json.Serialize(new { model = model.Text.Trim(), stream = false, options = new { num_predict = 32 },
                    prompt = "Translate the user's tile destination on a 12 by 12 grid into x,y. Coordinates begin at 1 (top left). Output only x,y or NONE for unsupported tasks. User request: " + request });
                string reply = await client.UploadStringTaskAsync(new Uri("http://127.0.0.1:11434/api/generate"),body);
                var response = json.Deserialize<Dictionary<string,object>>(reply);
                if (IsDisposed) return;
                if (response == null || !response.ContainsKey("response") || !Parse(Convert.ToString(response["response"]),out goal))
                    throw new InvalidOperationException("Ollama did not return a usable goal tile.");
                if (MessageBox.Show("Use tile " + Coordinate(goal) + " and remember this wording?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                aliases[request] = goal;
                File.WriteAllText(Path.Combine(folder,"prompts.json"),json.Serialize(aliases));
                OpenGoal(goal);
            }
        } catch (Exception error) {
            if (!IsDisposed) MessageBox.Show(error.Message,Text);
        } finally { resolving = false; }
    }
    string PolicyPath(int goal) { return Path.Combine(folder,"goal-" + goal + ".bin"); }
    void OpenGoal(int goal) {
        Save();
        agent = new Agent(goal);
        try {
            using (var reader = new BinaryReader(File.OpenRead(PolicyPath(goal)))) {
                agent.Episodes = reader.ReadInt32();
                agent.Wins = reader.ReadInt32();
                for (int s = 0; s < 144; s++) for (int a = 0; a < 4; a++) agent.Q[s,a] = reader.ReadDouble();
            }
        } catch (IOException) { agent = new Agent(goal); }
        ResetReplay();
        RefreshStatus();
    }
    void Save() {
        if (agent == null) return;
        string target = PolicyPath(agent.Goal), pending = target + ".tmp";
        try {
            using (var writer = new BinaryWriter(File.Create(pending))) {
                writer.Write(agent.Episodes);
                writer.Write(agent.Wins);
                foreach (double value in agent.Q) writer.Write(value);
            }
            if (File.Exists(target)) File.Replace(pending,target,null);
            else File.Move(pending,target);
        } catch (IOException error) { MessageBox.Show(error.Message,Text); }
    }
    [STAThread]
    static int Main(string[] args) {
        if (args.Length == 1 && args[0] == "--self-test") {
            foreach (int goal in new[] { 143, 132, 11, 65 }) {
                var agent = new Agent(goal);
                if (agent.Evaluate() != 0) return 1;
                for (int i = 0; i < 2500; i++) agent.Train();
                if (agent.Evaluate() <= 0 || agent.Wins == 0) return 2;
            }
            int parsed;
            return Parse("Go to 6, 7",out parsed) && parsed == 77 && !Parse("go to 5, 1",out parsed) ? 0 : 3;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new App());
        return 0;
    }
}
