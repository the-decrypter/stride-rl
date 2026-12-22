# STRIDE RL 3

**Simulation, Trial, Reward, Improvement, Decision, Exploration**

STRIDE is a standalone Windows reinforcement-learning simulator. Its rolling agent starts with a randomly initialized neural network and learns to drive toward a green target. Run **Stride.exe** from the GitHub release on Windows 10 or 11.

## Watch it learn

- **Untrained demo** shows what the same practice setup looks like with random weights.
- **Practice** tests a snapshot of the current policy on a shorter run. When training has advanced, the next attempt uses updated weights.
- **Full course** uses a frozen snapshot of the policy across the 400 × 250 arena. Its actions are sampled from the learned policy, the same way as during training.
- **Goal-only reward** removes the small progress reward and the time cost. The sparse and shaped modes save separate policy checkpoints.
- **Reset brain** starts a fresh network. **Pause / resume** pauses the trainer and viewer. The view-speed slider changes the physics steps shown per frame. Training has its own uncapped worker.

## What the agent learns

The sphere moves through a continuous position and velocity simulation. A motor command applies force along one of four axes, and obstacle contacts change its velocity. The policy gets target direction and distance, velocity, and four obstacle sensors. It starts without a map, demonstrations, or pretrained weights. A small actor-critic neural network uses PPO-style clipped updates with generalized advantage estimation. Training gradually expands the starting distance as the agent improves.

The default reward follows the rolling-agent exercise in [commonLuke’s video](https://www.youtube.com/watch?v=SVn2z-IzFNY): a small reward for getting closer and a larger reward at the target. Goal-only mode uses the same sensors and curriculum with a single terminal success reward.

The app uses a CPU worker for training and WPF hardware-accelerated graphics where available. Pass `--software-rendering` to force software graphics. No Unity, external ML runtime, or pretraining is required. The project covers the rolling-agent exercise. The video’s humanoid uses a different physics and control task.

## Chat

Try **status**, **find the green dot**, **full course**, **pause**, **resume**, or **practice**. These phrases work offline. For open-ended chat, enter a model installed in a local Ollama instance. Ollama receives session statistics and recent chat, and can use its configured GPU backend. It has no control over the simulation or its rewards.

## Build and test

Run `powershell -ExecutionPolicy Bypass -File build.ps1` from this checkout. Run `Start-Process .\Stride.exe -ArgumentList '--self-test' -Wait -PassThru` and check for exit code zero. The fixed-seed test compares untrained and trained performance, runs full-arena trials, and checks goal-only learning. Training weights are saved under `%LOCALAPPDATA%\StrideRL` on close or when switching reward modes.
