# STRIDE RL 4

A standalone 2D Windows lab for optimizing decisions using scalar rewards. Download **Stride.exe** from Releases.

## Survey

The environment picks a random sector inside a 1 trillion × 100 billion coordinate space. It generates a 25 × 25 local map, places walls, and selects a random reachable green target away from the start. The global view locates this sector. The local view shows every tile, the target, and a sampled action sequence. Cells outside the sector are coordinate space and are left unsimulated.

The optimizer generates random action sequences, tests them, and mutates sequences that scored well. It gets no position, sensor, target coordinate, or distance hint. Hitting walls lowers the score. Reaching the target earns a positive score that favors shorter successful sequences. The renderer can see the map for the human observer. It runs independently of the search.

## Job scheduling

Enter job durations and a worker count, then select **Optimize schedule**. The same optimizer proposes assignments and receives the negative completion time as feedback. The screen reports the best candidate and a lower bound. **Copy schedule** exports the assignment. The built-in problem assumes jobs are independent, one worker executes each job, and workers are identical.

## Performance and chat

Search runs without a fixed rate limit on the selected number of CPU workers. **Apply workers** starts fresh on the current experiment. The live counters show trials, decisions, and the process's share of total system CPU capacity. **Pause / resume** halts or restarts the experiments. The trainer runs on the CPU.

**Chat** accepts local commands `status`, `pause`, and `resume`. Enter the name of an installed local Ollama model to ask open-ended questions about current metrics. Ollama uses its configured hardware backend and operates independently of the search.

## Build and verify

Run `powershell -ExecutionPolicy Bypass -File build.ps1` on Windows. To test reward-only search and scheduling, launch `Stride.exe --self-test`. You can append an output filename to save the results. Run `Stride.exe --benchmark report.txt` to measure workload using all but one logical CPU worker for three seconds.
