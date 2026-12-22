---
title: Longer tests
description: Throughput runs, connected sessions, logs and recordings with pdn-ofdm.
next: report.html
nexttitle: Report your results
---

Once a ping works, these runs exercise the link properly. Add your usual `--device`, `--ptt` and `--call` to each command; they are left out here to keep the lines short.

## Let the rates settle: `traffic`

At one end:

```sh
pdn-ofdm listen ...
```

At the other:

```sh
pdn-ofdm traffic ... --to M0XYZ-1 --duration 120
```

This sends small test messages (datagrams) one after another for two minutes. That gives the two stations enough to work with: watch the `out` and `back` rates in the [status line](reading-the-output.html) climb and settle. Those rates are the result.

When it ends, the sender prints what it sent:

```
Traffic sent to M0XYZ-1: 61 sent, 61 transmitted, 0 dropped, 1.3 kbit/s out
```

The listener prints what arrived when you stop it with Ctrl-C:

```
Traffic from G4ABC-1: 60 received, 1 lost, 0 duplicates, 19860 bytes, 1.2 kbit/s in, 60 bursts decoded, 1 failed
```

The kbit/s figures here are low on purpose and are not the speed of the link. `traffic` sends one small datagram at a time and waits its turn between each. The listener's figure is averaged from when `listen` started. To time a real transfer, use `call --get` below.

To exercise both directions at once, run `traffic` at both ends, each pointing `--to` at the other.

The default run is five minutes. Your transmitter will be keyed for much of that time, so keep the power modest and watch its temperature on the first long run.

## A real session: `answer` and `call`

These run a connected AX.25 session over the modem (AX.25 is the usual packet radio link protocol), as a packet node would. Both need a plain callsign with an optional suffix from 0 to 15, such as `G4ABC-1`.

At one end:

```sh
pdn-ofdm answer ...
```

At the other, fetch 50,000 bytes and time them:

```sh
pdn-ofdm call ... --to M0XYZ-1 --get 50000
```

It prints the throughput and how many frames had to be sent again. Without `--get`, `call` is interactive: type a line and the other end echoes it. Type `BYE` to disconnect.

If the other station is not there, `call` keeps trying for several minutes before it gives up. Ctrl-C stops it: the first press sends a disconnect, a second stops at once.

## Keep a record

Add these to any command. They are what we ask for when you [report results](report.html).

| Option | What you get |
| --- | --- |
| `--log run.txt` | Everything printed on screen, with times |
| `--runlog run.jsonl` | One line of figures for every burst sent, received or missed |
| `--detail` | More on screen: measured quality, why a burst failed, timing |
| `--record rx.wav` | The received audio, so a problem can be replayed |

`--log` and `--runlog` add to a file that already exists, so use a new name for each run. A recording grows by about 350 MB an hour: check you have the disk space, and keep recordings to an hour or two.

## What to try

- **Leave it running.** A two-minute `traffic` run tells you more than ten pings.
- **Both directions.** They are often different. One end may hear much better than the other.
- **A poorer path.** Reduce power or add attenuation and watch the rate step down and recover.
- **After a break.** Stop for a quarter of an hour, then run again. The stations start from cold and should climb back.
