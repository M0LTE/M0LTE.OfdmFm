---
title: Report your results
description: What to send, and where, after trying OFDM-FM.
---

Good and bad results are equally useful. A link that just worked on radios we have never tried tells us as much as one that did not.

## Where

Open an issue at [github.com/M0LTE/M0LTE.OfdmFm/issues](https://github.com/M0LTE/M0LTE.OfdmFm/issues). One issue per pair of stations is fine; add to it as you try more.

## What to tell us

For each end of the link:

- The version line (`pdn-ofdm --version`).
- The radio, and how the audio is connected: data port or speaker and microphone.
- The sound interface and the kind of PTT.
- The computer.

For the path:

- Band and channel width, and the bandwidth limit you set, if any.
- Roughly how far, and what kind of path: line of sight, across a town, bench with attenuators.
- Power.

And what happened: the rates you saw each way, whether they held, and anything that surprised you.

## What to attach

Run a two-minute `traffic` test at each end with a log:

```sh
pdn-ofdm traffic ... --to M0XYZ-1 --duration 120 --detail --log run.txt --runlog run.jsonl
```

Attach `run.txt` and `run.jsonl` from both ends. They hold times, callsigns and signal figures, and nothing else about your system.

If something went wrong and you can reproduce it, add `--record rx.wav` at the receiving end. A recording lets us replay exactly what your radio heard. They are large (about 350 MB an hour), so keep the run short and compress the file, or say you have it and we will arrange a way to send it.

## What happens next

We read every report. If we can reproduce a problem from your logs we will fix it and say which release has the fix. Remember to update both ends together.
