---
title: Install
description: Install pdn-ofdm from the packet-net apt repository.
next: radio-setup.html
nexttitle: Set up your radio
---

`pdn-ofdm` is one package. It carries everything it needs, runs by hand, and installs no service.

## Add the repository and install

```sh
curl -fsSL https://packet-net.github.io/apt/pubkey.asc | sudo gpg --dearmor -o /usr/share/keyrings/packet-net.gpg
echo "deb [signed-by=/usr/share/keyrings/packet-net.gpg] https://packet-net.github.io/apt ./" | sudo tee /etc/apt/sources.list.d/packet-net.list
sudo apt update
sudo apt install pdn-ofdm
```

The pages that follow also use the standard ALSA tools:

```sh
sudo apt install alsa-utils
```

Check the install:

```sh
pdn-ofdm --version
```

You should see a line like `pdn-ofdm X.Y.Z, M0LTE.OfdmFm 0.9.0`. The second figure is the modem itself. **Both ends of a link need the same versions**, so compare this line with the other station's before you start. Version 0.9.0 has a new on-air format and does not work with 0.8.x; upgrade both ends together. See [What's new in 0.9.0](whats-new.html).

## Let your user reach the devices

Your user needs to be in the `audio` group for the sound card and a CM108 PTT, and in `dialout` for a serial PTT:

```sh
sudo usermod -aG audio,dialout $USER
```

Log out and back in for it to take effect.

The package installs the rule that opens a CM108 or AIOC PTT to the `audio` group. If you had the interface plugged in while installing, replug it once.

## Find your devices

**The sound card.** List the cards and note the name of your radio interface:

```sh
aplay -L | grep plughw
```

A typical USB interface appears as `plughw:CARD=Device,DEV=0`. Use the name exactly as printed.

**A CM108 or AIOC PTT.** Linux gives the interface's control channel a name like `/dev/hidraw0`. Find the number:

```sh
grep -ilE '0d8c|1209.*7388' /sys/class/hidraw/*/device/uevent
```

If that prints `/sys/class/hidraw/hidraw0/device/uevent`, your PTT is `cm108:/dev/hidraw0`. Add `:N` for a GPIO pin other than 3. The number can change when you replug the interface, so check it again if the PTT stops working.

**A serial PTT.** Use `serial:/dev/ttyUSB0` for RTS, or `serial:/dev/ttyUSB0:dtr` for DTR.

If another program is using the sound card, stop it first. The modem needs the card to itself.

## Keep it up to date

```sh
sudo apt update && sudo apt install --only-upgrade pdn-ofdm
```

Update both ends together.
