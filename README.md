# STRIDE RL 2

**Simulation, Trial, Reward, Improvement, Decision, Exploration**

An agent starts in an unfamiliar 100,000-tile maze with one objective: reach the green dot. The desktop app shows a 3D replay of the learned route. Download **Stride.exe** from Releases and run it on Windows 10 or 11.

## Training

The 400 × 250 maze contains walls and extra passages that differ with each seed. The learner starts with an empty transition map and discovers passages by attempting moves. The environment reports the resulting tile and a reward only when the agent reaches the green dot. The learner receives no goal coordinates, distance hint, example route, or pretrained weights.

The agent uses a systematic exploration strategy and learns a model of traversable passages. Once it gets the first reward, it plans a route through the passages it has observed. It keeps exploring to discover shortcuts, then displays the shortest route through the learned map. This is model-based navigation with sparse rewards. The 3D replay depicts grid actions using a sphere and walls.

Training runs uncapped on a CPU worker and ends when every tile has been explored. Replay speed affects only how fast the display moves. Windows WPF uses hardware acceleration for 3D rendering when available. To request software graphics, launch with `--software-rendering`. Training uses the CPU in either mode.

The rolling-object idea comes from [commonLuke’s video](https://www.youtube.com/watch?v=SVn2z-IzFNY). STRIDE implements a standalone maze experiment with its own renderer.

## Chat

Type **status**, **find the green dot**, **new maze**, **pause**, **resume**, or **replay**. These commands work offline.

Enter the name of an installed Ollama model to chat about the current run in natural language. The optional model runs through the local Ollama server and receives the run statistics, along with recent messages from the current maze. Ollama chooses its own CPU or GPU backend. The maze learner functions without Ollama.

## Build and test

Run `powershell -ExecutionPolicy Bypass -File build.ps1` from the checkout. The script uses the Windows .NET Framework C# compiler. Run `Start-Process .\Stride.exe -ArgumentList '--self-test' -Wait -PassThru` and check for exit code zero to verify exploration and route legality on three fixed seeds.

The [original tabular version](https://github.com/the-decrypter/stride-rl/releases/tag/v1.0.0) is available as a separate release.
