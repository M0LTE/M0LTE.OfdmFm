---
title: Longer tests
description: Throughput runs, connected sessions, logs and recordings with pdn-ofdm.
next: report.html
nexttitle: Report your results
---

Once a ping works, these runs show what the link can really do. Add your usual `--device`, `--ptt` and `--call` to each command; they are left out here to keep the lines short.

## Throughput: `traffic`

At one end:

```sh
pdn-ofdm listen ...
```

At the other:

```sh
pdn-ofdm traffic ... --to M0XYZ-1 --duration 120
```

This sends test data back to back for two minutes and then prints what was sent, what arrived and the throughput. The listening end prints its own summary when you stop it:

```
Traffic sent to M0XYZ-1: 12 sent, 12 transmitted, 0 dropped, 3.2 kbit/s out
Traffic from G4ABC-1: 11 received, 1 lost, 0 duplicates, 1408 bytes, 2.9 kbit/s in, 11 bursts decoded, 0 failed
```

To test both directions at once, run `traffic` at both ends, each pointing `--to` at the other.

The default run is five minutes. Your transmitter will be keyed for much of that time, so keep the power modest and watch its temperature on the first long run.

## A real session: `answer` and `call`

These run an AX.25 connection over the modem, as a packet node would.

At one end:

```sh
pdn-ofdm answer ...
```

At the other, fetch 50,000 bytes and time them:

```sh
pdn-ofdm call ... --to M0XYZ-1 --get 50000
```

It prints the throughput and how many frames had to be sent again. Without `--get`, `call` is interactive: type a line and the other end echoes it. Type `BYE` to disconnect.

If the other station is not there, `call` keeps trying for several minutes before it gives up. Ctrl-C stops it.

## Keep a record

Add these to any command. They are what we ask for when you [report results](report.html).

| Option | What you get |
| --- | --- |
| `--log run.txt` | Everything printed on screen, with times |
| `--runlog run.jsonl` | One line of figures for every burst sent, received or missed |
| `--detail` | More on screen: measured quality, why a burst failed, timing |
| `--record rx.wav` | The received audio, so a problem can be replayed |

A recording grows by about 350 MB an hour. Check you have the disk space, and keep recordings to an hour or two.

## What to try

- **Leave it running.** Rates climb over the first minute or two. A two-minute `traffic` run tells you more than ten pings.
- **Both directions.** They are often different. One end may hear much better than the other.
- **A poorer path.** Reduce power or add attenuation and watch the rate step down and recover.
- **After a break.** Stop for a quarter of an hour, then run again. The stations start from cold and should climb back.
