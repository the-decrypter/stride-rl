using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

sealed class Desktop : Window {
    readonly Viewport3D view = new Viewport3D();
    readonly ModelVisual3D scene = new ModelVisual3D();
    readonly TextBlock stats = new TextBlock { Margin = new Thickness(16, 8, 16, 8), TextWrapping = TextWrapping.Wrap };
    readonly TextBox chat = new TextBox();
    readonly TextBox model = new TextBox { Width = 150, ToolTip = "Optional installed Ollama model" };
    readonly Slider replaySpeed = new Slider { Minimum = 1, Maximum = 42, Value = 3, Width = 115, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Physics steps per display frame" };
    readonly CheckBox sparseReward = new CheckBox { Content = "Goal-only reward", Foreground = Brushes.WhiteSmoke, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12,0,0,0) };
    readonly ListBox messages = new ListBox { Height = 145 };
    readonly DispatcherTimer repaint = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
    readonly List<Dictionary<string,string>> conversation = new List<Dictionary<string,string>>();
    readonly Random previewRandom = new Random(223);
    readonly Policy previewPolicy = new Policy(new Random(0));
    readonly float[] previewInput = new float[Policy.Inputs], previewHidden = new float[Policy.Hidden], previewOutput = new float[5];
    Coach training;
    Arena preview;
    Model3DGroup terrain;
    ModelVisual3D agentVisual, targetVisual;
    int viewedX = int.MinValue, viewedZ = int.MinValue;
    bool paused, requesting, fullCourse, previewWon, untrained;
    int worldVersion;
    float closest;

    Desktop() {
        Title = "STRIDE RL 3 | Rolling Agent";
        Width = 965; Height = 800; MinWidth = 680; MinHeight = 600;
        Background = Brush(13,21,33);
        Foreground = Brushes.WhiteSmoke;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(12,10,12,4) };
        Button(bar,"Reset brain",delegate {
            if (MessageBox.Show(this,"Discard the current policy and start with random weights?",Title,MessageBoxButton.YesNo) == MessageBoxResult.Yes) NewRun(false);
        });
        Button(bar,"Pause / resume",delegate { SetPaused(!paused); });
        Button(bar,"Full course",delegate { StartPreview(true,false); });
        Button(bar,"Practice",delegate { StartPreview(false,false); });
        Button(bar,"Untrained demo",delegate { StartPreview(false,true); });
        bar.Children.Add(new TextBlock { Text = "View speed", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,8,0) });
        bar.Children.Add(replaySpeed);
        bar.Children.Add(sparseReward);
        sparseReward.Click += delegate { SavePolicy(sparseReward.IsChecked != true); NewRun(true); };
        DockPanel.SetDock(bar,Dock.Top); root.Children.Add(bar);
        DockPanel.SetDock(stats,Dock.Top); root.Children.Add(stats);
        var chatPanel = new DockPanel { Margin = new Thickness(12,5,12,12) };
        var row = new DockPanel { Margin = new Thickness(0,6,0,0) };
        var send = new Button { Content = "Send", Padding = new Thickness(14,4,14,4), Margin = new Thickness(6,0,0,0) };
        send.Click += async delegate { await Send(); };
        DockPanel.SetDock(send,Dock.Right); row.Children.Add(send);
        var modelPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8,0,0,0) };
        modelPanel.Children.Add(new TextBlock { Text = "Ollama model", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,6,0) });
        modelPanel.Children.Add(model);
        DockPanel.SetDock(modelPanel,Dock.Right); row.Children.Add(modelPanel);
        chat.VerticalContentAlignment = VerticalAlignment.Center;
        chat.KeyDown += async delegate(object sender, KeyEventArgs args) {
            if (args.Key == Key.Enter) { args.Handled = true; await Send(); }
        };
        row.Children.Add(chat);
        DockPanel.SetDock(row,Dock.Bottom); chatPanel.Children.Add(row);
        messages.Background = Brush(24,36,53); messages.Foreground = Brushes.WhiteSmoke;
        chatPanel.Children.Add(messages);
        DockPanel.SetDock(chatPanel,Dock.Bottom); root.Children.Add(chatPanel);
        view.ClipToBounds = true;
        view.Children.Add(scene);
        root.Children.Add(view);
        Content = root;
        Say("STRIDE", "Try “status”, “find the green dot”, “full course”, “pause”, or “help”.");
        NewRun(true);
        repaint.Tick += delegate { RefreshView(); };
        repaint.Start();
        Closed += delegate { repaint.Stop(); training.Stop(); SavePolicy(sparseReward.IsChecked == true); };
    }

    static SolidColorBrush Brush(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r,g,b)); }
    static void Button(Panel panel, string name, Action clicked) {
        var button = new Button { Content = name, Padding = new Thickness(12,5,12,5), Margin = new Thickness(0,0,8,0) };
        button.Click += delegate { clicked(); };
        panel.Children.Add(button);
    }
    static string SavePath(bool sparse) {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StrideRL","rolling-v3-" + (sparse ? "sparse" : "shaped") + ".bin");
    }
    static float[] LoadPolicy(bool sparse) {
        try {
            using (var reader = new BinaryReader(File.OpenRead(SavePath(sparse)))) {
                if (reader.ReadInt32() != 3) return null;
                int length = reader.ReadInt32();
                if (length != new Policy(new Random(0)).Weights.Length) return null;
                var values = new float[length];
                for (int i = 0; i < length; i++) {
                    values[i] = reader.ReadSingle();
                    if (float.IsNaN(values[i]) || float.IsInfinity(values[i])) return null;
                }
                return values;
            }
        } catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
    void SavePolicy(bool sparse) {
        string file = SavePath(sparse);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            float[] values = training.Snapshot.Weights;
            using (var writer = new BinaryWriter(File.Create(file+".tmp"))) {
                writer.Write(3); writer.Write(values.Length);
                foreach (float value in values) writer.Write(value);
            }
            if (File.Exists(file)) File.Replace(file+".tmp",file,null);
            else File.Move(file+".tmp",file);
        } catch (IOException error) { Say("STRIDE","Could not save policy. " + error.Message); }
        catch (UnauthorizedAccessException error) { Say("STRIDE","Could not save policy. " + error.Message); }
    }
    void NewRun(bool restore) {
        if (training != null) training.Stop();
        worldVersion++;
        conversation.Clear();
        bool sparse = sparseReward.IsChecked == true;
        training = new Coach(Guid.NewGuid().GetHashCode(),sparse,restore ? LoadPolicy(sparse) : null);
        paused = false;
        previewPolicyStep = 0;
        StartPreview(false,false);
        training.Start();
    }
    void StartPreview(bool full, bool baseline) {
        fullCourse = full; untrained = baseline;
        preview = new Arena(sparseReward.IsChecked == true);
        preview.Reset(full ? previewRandom : new Random(112),22,full);
        preview.EnsureSpawn();
        closest = preview.Distance;
        previewWon = false;
        float[] weights = baseline ? new Policy(new Random(238)).Weights : training.Snapshot.Weights;
        Array.Copy(weights,previewPolicy.Weights,weights.Length);
        Draw();
    }
    void SetPaused(bool value) { paused = value; training.Pause(paused); }
    string Explain(RunStats snapshot) {
        return string.Format("{0:N0} physics steps  ·  {1:N0} episodes  ·  {2}/{3} recent successes  ·  spawn range {4:F0} m",
            snapshot.Steps,snapshot.Episodes,snapshot.RecentWins,snapshot.RecentEpisodes,snapshot.Range);
    }
    void RefreshView() {
        var snapshot = training.Snapshot;
        int limit = fullCourse ? 4000 : 220;
        if (!paused && !previewWon && preview.Steps < limit) {
            for (int i = 0; i < (int)replaySpeed.Value && !previewWon && preview.Steps < limit; i++) {
                preview.Observe(previewInput,0);
                previewPolicy.Forward(previewInput,0,previewHidden,previewOutput);
                int action = 0;
                if (fullCourse) action = Policy.Sample(previewOutput,previewRandom);
                else for (int a = 1; a < Policy.Actions; a++) if (previewOutput[a] > previewOutput[action]) action = a;
                preview.Step(action,out previewWon);
                closest = Math.Min(closest,preview.Distance);
            }
            Draw();
        }
        if (!paused && !fullCourse && !untrained && (previewWon || preview.Steps >= limit) &&
            snapshot.Steps > previewPolicyStep + 16384) {
            previewPolicyStep = snapshot.Steps;
            StartPreview(false,false);
        }
        stats.Text = string.Format("{0}   |   {1}   |   {2}\n{3}\n{4}: {5}  ·  closest {6:F1} m",
            paused ? "Paused" : "Training", sparseReward.IsChecked == true ? "Goal-only reward" : "Progress + goal reward",
            RenderOptions.ProcessRenderMode != System.Windows.Interop.RenderMode.SoftwareOnly && (RenderCapability.Tier >> 16) > 0
                ? "GPU-capable graphics" : "Software graphics",Explain(snapshot),
            untrained ? "Untrained policy" : fullCourse ? "Full course" : "Practice",
            previewWon ? "target reached" : preview.Steps >= limit ? "time limit" : preview.Distance.ToString("F1")+" m to target",closest);
    }
    long previewPolicyStep;
    void Say(string from, string line) {
        var text = new TextBlock { Text = from + " · " + line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5) };
        messages.Items.Add(text);
        messages.ScrollIntoView(text);
    }
    async Task Send() {
        string input = chat.Text.Trim();
        if (input.Length == 0 || requesting) return;
        if (input.Length > 1200) { Say("STRIDE","Keep the message under 1,200 characters."); return; }
        chat.Clear();
        Say("You",input);
        string command = input.TrimEnd('.','!','?').ToLowerInvariant();
        if (command == "status" || command == "how are you doing") { Say("STRIDE",Explain(training.Snapshot)); return; }
        if (command == "full course") { StartPreview(true,false); Say("STRIDE","Testing a frozen policy across the full arena."); return; }
        if (command == "find the green dot" || command == "resume") {
            SetPaused(false); StartPreview(false,false);
            Say("STRIDE",Explain(training.Snapshot)); return;
        }
        if (command == "pause") { SetPaused(true); Say("STRIDE","Paused."); return; }
        if (command == "replay" || command == "practice") { StartPreview(false,false); Say("STRIDE","Practice run restarted."); return; }
        if (command == "help" || model.Text.Trim().Length == 0) {
            Say("STRIDE","Local commands: status, find the green dot, full course, pause, resume, practice. Enter an installed Ollama model for open-ended chat about the run.");
            return;
        }
        requesting = true;
        int version = worldVersion;
        string selectedModel = model.Text.Trim();
        try {
            var json = new JavaScriptSerializer();
            var thread = new List<Dictionary<string,string>>();
            thread.Add(Message("system","You are STRIDE's chat interface. You cannot control the simulator. The rolling agent uses PPO and observes direction to the target, velocity and local obstacle sensors. Latest measured status: " + Explain(training.Snapshot)));
            thread.AddRange(conversation);
            thread.Add(Message("user",input));
            using (var client = new WebClient { Encoding = Encoding.UTF8, Proxy = null }) {
                client.Headers[HttpRequestHeader.ContentType] = "application/json";
                string data = json.Serialize(new { model = selectedModel, messages = thread, stream = false, options = new { num_predict = 256 } });
                string result = await client.UploadStringTaskAsync(new Uri("http://127.0.0.1:11434/api/chat"),data);
                if (!IsLoaded) return;
                if (version != worldVersion) { Say("STRIDE","The training run changed while Ollama was answering. Ask again for the current run."); return; }
                var reply = json.Deserialize<Dictionary<string,object>>(result);
                var message = (Dictionary<string,object>)reply["message"];
                string content = Convert.ToString(message["content"]);
                conversation.Add(Message("user",input));
                conversation.Add(Message("assistant",content));
                if (conversation.Count > 12) conversation.RemoveRange(0,2);
                Say("Ollama",content);
            }
        } catch (Exception error) { if (IsLoaded) Say("STRIDE","Ollama request failed. " + error.Message); }
        finally { requesting = false; }
    }
    static Dictionary<string,string> Message(string role, string content) {
        return new Dictionary<string,string> { {"role",role},{"content",content} };
    }

    void Draw() {
        double x = preview.X, z = preview.Z;
        if (agentVisual == null) {
            var ball = new Model3DGroup();
            Add(ball,Sphere(0,0,0,Arena.Radius),Brush(236,161,48));
            Add(ball,Sphere(0,Arena.Radius*.89,0,.17),Brush(255,235,174));
            ball.Freeze();
            agentVisual = new ModelVisual3D { Content = ball };
            var objective = new Model3DGroup();
            var pedestal = new MeshGeometry3D();
            Box(pedestal,-.72,0,-.72,1.44,.16,1.44);
            Add(objective,pedestal,Brush(10,96,72));
            var cube = new MeshGeometry3D();
            Box(cube,-.48,.16,-.48,.96,.96,.96);
            Add(objective,cube,Brush(34,245,138));
            objective.Freeze();
            targetVisual = new ModelVisual3D { Content = objective };
            scene.Children.Add(agentVisual); scene.Children.Add(targetVisual);
        }
        if (terrain == null || Math.Abs(viewedX-x) >= 8 || Math.Abs(viewedZ-z) >= 8) {
            viewedX = (int)x; viewedZ = (int)z;
            terrain = new Model3DGroup();
            terrain.Children.Add(new AmbientLight(Color.FromRgb(145,155,172)));
            terrain.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-.7,-1,-.5)));
            var floor = new MeshGeometry3D();
            var accents = new MeshGeometry3D();
            var walls = new MeshGeometry3D();
            int left = Math.Max(0,viewedX-28), right = Math.Min(Arena.Width,viewedX+29);
            int near = Math.Max(0,viewedZ-28), far = Math.Min(Arena.Depth,viewedZ+29);
            Box(floor,left,-.09,near,right-left,.09,far-near);
            for (int i = left; i < right; i++) for (int j = near; j < far; j++) {
                if (Arena.Barrier(i,j)) Box(walls,i,0,j,1,1.35,1);
                else if (i%4 == 0 && j%4 == 0) Box(accents,i+.02,0,j+.02,.12,.007,.12);
            }
            Add(terrain,floor,Brush(34,54,76));
            Add(terrain,accents,Brush(81,113,140));
            Add(terrain,walls,Brush(104,125,152));
            terrain.Freeze();
            scene.Content = terrain;
        }
        var roll = new Transform3DGroup();
        roll.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1,0,0),preview.RollX*180/Math.PI)));
        roll.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,0,1),preview.RollZ*180/Math.PI)));
        roll.Children.Add(new TranslateTransform3D(x,Arena.Radius,z));
        agentVisual.Transform = roll;
        targetVisual.Transform = new TranslateTransform3D(preview.GX,0,preview.GZ);
        view.Camera = new PerspectiveCamera(new Point3D(x+8,17,z+13),new Vector3D(-8,-16.4,-13),new Vector3D(0,1,0),55);
    }
    static void Add(Model3DGroup group, MeshGeometry3D mesh, Brush color) {
        var material = new DiffuseMaterial(color);
        group.Children.Add(new GeometryModel3D(mesh,material) { BackMaterial = material });
    }
    static void Quad(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c, Point3D d) {
        int offset = mesh.Positions.Count;
        mesh.Positions.Add(a); mesh.Positions.Add(b); mesh.Positions.Add(c); mesh.Positions.Add(d);
        mesh.TriangleIndices.Add(offset); mesh.TriangleIndices.Add(offset+1); mesh.TriangleIndices.Add(offset+2);
        mesh.TriangleIndices.Add(offset); mesh.TriangleIndices.Add(offset+2); mesh.TriangleIndices.Add(offset+3);
    }
    static void Box(MeshGeometry3D mesh,double x,double y,double z,double w,double h,double d) {
        var a = new Point3D(x,y,z); var b = new Point3D(x+w,y,z);
        var c = new Point3D(x+w,y,z+d); var e = new Point3D(x,y,z+d);
        var f = new Point3D(x,y+h,z); var g = new Point3D(x+w,y+h,z);
        var i = new Point3D(x+w,y+h,z+d); var j = new Point3D(x,y+h,z+d);
        Quad(mesh,f,j,i,g); Quad(mesh,a,b,g,f); Quad(mesh,b,c,i,g);
        Quad(mesh,c,e,j,i); Quad(mesh,e,a,f,j);
    }
    static MeshGeometry3D Sphere(double x,double y,double z,double radius) {
        const int rings = 10, slices = 18;
        var mesh = new MeshGeometry3D();
        for (int ring = 0; ring <= rings; ring++) {
            double phi = Math.PI * ring / rings;
            for (int slice = 0; slice <= slices; slice++) {
                double theta = 2 * Math.PI * slice / slices;
                var normal = new Vector3D(Math.Sin(phi)*Math.Cos(theta),Math.Cos(phi),Math.Sin(phi)*Math.Sin(theta));
                mesh.Positions.Add(new Point3D(x,y,z)+radius*normal);
                mesh.Normals.Add(normal);
                if (ring == rings || slice == slices) continue;
                int a = ring*(slices+1)+slice, b = a+slices+1;
                mesh.TriangleIndices.Add(a); mesh.TriangleIndices.Add(a+1); mesh.TriangleIndices.Add(b);
                mesh.TriangleIndices.Add(b); mesh.TriangleIndices.Add(a+1); mesh.TriangleIndices.Add(b+1);
            }
        }
        return mesh;
    }
    [STAThread]
    static int Main(string[] args) {
        int test = Array.IndexOf(args,"--self-test");
        if (test >= 0) return Evaluation.SelfTest(test+1 < args.Length ? args[test+1] : null);
        if (Array.IndexOf(args,"--software-rendering") >= 0) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        return new Application().Run(new Desktop());
    }
}
