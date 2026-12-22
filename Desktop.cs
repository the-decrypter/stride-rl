using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading;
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
    readonly Slider replaySpeed = new Slider { Minimum = 1, Maximum = 40, Value = 8, Width = 115, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Moves per replay frame" };
    readonly ListBox messages = new ListBox { Height = 145 };
    readonly DispatcherTimer repaint = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
    readonly List<Dictionary<string,string>> conversation = new List<Dictionary<string,string>>();
    Maze maze;
    Training training;
    bool paused, requesting;
    int replayIndex, shown = -1, worldVersion;
    int[] lastRoute;

    Desktop() {
        Title = "STRIDE RL 2 | Green Dot";
        Width = 965; Height = 800; MinWidth = 680; MinHeight = 600;
        Background = Brush(13,21,33);
        Foreground = Brushes.WhiteSmoke;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel();
        var bar = new WrapPanel { Margin = new Thickness(12,10,12,4) };
        Button(bar,"New maze",delegate { NewMaze(Guid.NewGuid().GetHashCode()); });
        Button(bar,"Pause / resume",delegate { TogglePause(); });
        Button(bar,"Restart replay",delegate { replayIndex = 0; shown = -1; });
        bar.Children.Add(new TextBlock { Text = "Replay speed", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,8,0) });
        bar.Children.Add(replaySpeed);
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
        Say("STRIDE", "Try “status”, “find the green dot”, “new maze”, “pause”, or “help”.");
        NewMaze(Guid.NewGuid().GetHashCode());
        repaint.Tick += delegate { RefreshView(); };
        repaint.Start();
        Closed += delegate { repaint.Stop(); training.Cancel(); };
    }

    static SolidColorBrush Brush(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r,g,b)); }
    static void Button(Panel panel, string name, Action clicked) {
        var button = new Button { Content = name, Padding = new Thickness(12,5,12,5), Margin = new Thickness(0,0,8,0) };
        button.Click += delegate { clicked(); };
        panel.Children.Add(button);
    }
    void NewMaze(int seed) {
        if (training != null) training.Cancel();
        worldVersion++;
        conversation.Clear();
        maze = new Maze(seed);
        training = new Training(maze.Act,seed);
        paused = false; replayIndex = 0; shown = -1; lastRoute = null;
        training.Start();
        RefreshView();
    }
    void TogglePause() { paused = !paused; training.Pause(paused); RefreshView(); }
    string Explain(TrainingSnapshot snapshot) {
        string route = snapshot.Route == null ? "Green dot still undiscovered." :
            string.Format("Reward first found after exploring {0:N0} tiles. Learned route: {1:N0} moves (first route: {2:N0}).",snapshot.FirstRewardAt,snapshot.Route.Length-1,snapshot.FirstRouteLength);
        return string.Format("{0:N0} of {1:N0} tiles explored. {2:N0} actions in {3:F3} seconds. {4}",
            snapshot.Visited,Maze.Count,snapshot.Actions,snapshot.Seconds,route);
    }
    void RefreshView() {
        var snapshot = training.Snapshot;
        int[] route = snapshot.Route;
        if (lastRoute != route) { replayIndex = 0; lastRoute = route; }
        int cell = route == null ? snapshot.Cell : route[Math.Min(replayIndex,route.Length-1)];
        if (!paused && route != null && replayIndex < route.Length-1)
            replayIndex = Math.Min(route.Length-1,replayIndex+(int)replaySpeed.Value);
        if (shown != cell) { Draw(cell); shown = cell; }
        stats.Text = string.Format("Seed {0}   |   {1}   |   Graphics tier {2}\n{3}",
            maze.Seed, paused ? "Paused" : snapshot.Complete ? "Learning complete · policy replay" : "Exploring",
            RenderCapability.Tier >> 16, Explain(snapshot));
    }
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
        if (command == "new maze") { NewMaze(Guid.NewGuid().GetHashCode()); Say("STRIDE","New maze started with an empty map."); return; }
        if (command == "find the green dot" || command == "resume") {
            paused = false; training.Pause(false);
            Say("STRIDE",Explain(training.Snapshot)); return;
        }
        if (command == "pause") { if (!paused) TogglePause(); Say("STRIDE","Paused."); return; }
        if (command == "replay") { replayIndex = 0; shown = -1; Say("STRIDE","Replay reset."); return; }
        if (command == "help" || model.Text.Trim().Length == 0) {
            Say("STRIDE","Local commands: status, find the green dot, new maze, pause, resume, replay. Enter an installed Ollama model for open-ended chat about the run.");
            return;
        }
        requesting = true;
        int version = worldVersion;
        string selectedModel = model.Text.Trim();
        try {
            var json = new JavaScriptSerializer();
            var thread = new List<Dictionary<string,string>>();
            thread.Add(Message("system","You are STRIDE's chat interface. You cannot control the simulator. Explain the maze learner using this latest measured status: " + Explain(training.Snapshot)));
            thread.AddRange(conversation);
            thread.Add(Message("user",input));
            using (var client = new WebClient { Encoding = Encoding.UTF8, Proxy = null }) {
                client.Headers[HttpRequestHeader.ContentType] = "application/json";
                string data = json.Serialize(new { model = selectedModel, messages = thread, stream = false, options = new { num_predict = 256 } });
                string result = await client.UploadStringTaskAsync(new Uri("http://127.0.0.1:11434/api/chat"),data);
                if (!IsLoaded) return;
                if (version != worldVersion) { Say("STRIDE","The maze changed while Ollama was answering. Ask again for the current run."); return; }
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

    void Draw(int cell) {
        int x = cell % Maze.Width, z = cell / Maze.Width;
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(135,145,160)));
        group.Children.Add(new DirectionalLight(Colors.White,new Vector3D(-0.7,-1,-0.5)));
        var floor = new MeshGeometry3D();
        var walls = new MeshGeometry3D();
        int left = Math.Max(0,x-8), right = Math.Min(Maze.Width-1,x+8);
        int near = Math.Max(0,z-8), far = Math.Min(Maze.Height-1,z+8);
        for (int row = near; row <= far; row++) for (int col = left; col <= right; col++) {
            int tile = row * Maze.Width + col;
            double u = col-x, v = row-z;
            Box(floor,u+.035,-.09,v+.035,.93,.09,.93);
            if (!maze.HasDoor(tile,0)) Box(walls,u,0,v-.035,1,.30,.07);
            if (!maze.HasDoor(tile,3)) Box(walls,u-.035,0,v,.07,.30,1);
            if (row == far && !maze.HasDoor(tile,2)) Box(walls,u,0,v+.965,1,.30,.07);
            if (col == right && !maze.HasDoor(tile,1)) Box(walls,u+.965,0,v,.07,.30,1);
        }
        Add(group,floor,Brush(33,53,77));
        Add(group,walls,Brush(107,133,163));
        Add(group,Sphere(.5,.32,.5,.30),Brush(255,189,69));
        int gx = maze.Goal % Maze.Width, gz = maze.Goal / Maze.Width;
        if (gx >= left && gx <= right && gz >= near && gz <= far)
            Add(group,Sphere(gx-x+.5,.34,gz-z+.5,.32),Brush(28,240,135));
        group.Freeze();
        scene.Content = group;
        view.Camera = new PerspectiveCamera(new Point3D(7.7,13.5,11.5),new Vector3D(-7.2,-13.1,-11),new Vector3D(0,1,0),53);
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
    static int SelfTest() {
        foreach (int seed in new[] { 42, 103, -186 }) {
            var maze = new Maze(seed);
            var learner = new Training(maze.Act,seed);
            if (learner.Snapshot.Route != null) return 1;
            learner.Start();
            if (!SpinWait.SpinUntil(delegate { return learner.Snapshot.Complete; },10000)) { learner.Cancel(); return 2; }
            var result = learner.Snapshot;
            if (result.Visited != Maze.Count || result.FirstRewardAt < 1 || result.Route == null ||
                result.Route[0] != 0 || result.Route[result.Route.Length-1] != maze.Goal) return 3;
            for (int i = 1; i < result.Route.Length; i++) {
                bool found = false;
                for (int action = 0; action < 4; action++)
                    if (maze.Act(result.Route[i-1],action).Cell == result.Route[i]) found = true;
                if (!found) return 4;
            }
        }
        return 0;
    }
    [STAThread]
    static int Main(string[] args) {
        if (Array.IndexOf(args,"--self-test") >= 0) return SelfTest();
        if (Array.IndexOf(args,"--software-rendering") >= 0) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        return new Application().Run(new Desktop());
    }
}
