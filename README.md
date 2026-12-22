# STRIDE RL

**Simulation, Trial, Reward, Improvement, Decision, Exploration**

STRIDE RL is a Windows desktop experiment that trains a grid-navigation agent from scratch. Download **Stride.exe** from Releases and double-click it on Windows 10 or 11. It uses the Windows .NET Framework and runs locally on the CPU without Unity, downloaded weights, or a training dataset.

## Try it

- Watch the gold agent learn to reach the green tile. Arrows show the current policy and the status shows whether following that policy reaches the goal.
- Enter `Reach the top right` or `go to 6, 7` and select **Set goal**. Coordinates are one-based, from the top left.
- Pause to inspect the replay. **Reward move** and **Penalize move** update the most recent replay action. Resuming training continues to apply the simulator's rewards.
- **Reset training** clears the learning for the current goal after confirmation.

## Optional prompt interpretation

Enter the name of a model installed in a locally running Ollama instance. When an input is unfamiliar, STRIDE sends it to Ollama on loopback to suggest a goal coordinate. You can approve that coordinate and remember the exact phrase for future use. Goal navigation trains independently of Ollama. The prompt defines a goal within the grid simulator.

## Learning and storage

Q-learning starts with zero action values and explores by trial and error. The simulator rewards reaching the goal and penalizes extra steps, blocked moves, and red tiles. The replay visualizes the learned policy separately from exploratory training. Policies are saved per goal when switching goals or closing, under `%LOCALAPPDATA%\StrideRL`.

## Build and verify

Run `powershell -ExecutionPolicy Bypass -File build.ps1` from the checkout. The script uses the Windows .NET Framework C# compiler. `Start-Process .\Stride.exe -ArgumentList '--self-test' -Wait -PassThru` runs deterministic learning and input checks. An exit code of zero means they passed.
