#!/usr/bin/env python3
"""Shares the test classes out between CI machines.

    shard-tests.py TEST-EXECUTABLE SHARD SHARDS

Prints the -class arguments for one shard (0 to SHARDS - 1). Every class the executable lists goes to exactly one shard, so a new class needs no change here. The seconds below only balance
the shards: they are the slow classes' times on one core, and any class not named counts as DEFAULT.
"""
import subprocess
import sys

DEFAULT = 8
SECONDS = {
    "LinkStateTuneablesTests": 1400, "StationNumberClashTests": 315, "OccupiedBandwidthCapTests": 280, "StationNumbersTests": 255, "SoundingStationTests": 250,
    "StationReceivingTests": 220, "StationTraceTests": 215, "StationReportTests": 180, "DriveStationTests": 180, "LowCarrierSenseTests": 150, "HostileThreeStationTests": 135,
    "LinkAddressRunsAndAnswersTests": 130, "CapOrderingTests": 125, "CarrierSenseTests": 120, "StreamingBurstDetectorTests": 115, "CalibrationReviewTests": 100,
    "StationTraceScenarioTests": 95, "StationIdentifyFirstTests": 95, "OpenReceiverTests": 90, "CarrierSenseFloorTests": 85, "CutOpeningStationTests": 85, "HostileHiddenStationTests": 80,
    "StationAudioLayerTests": 75, "StationSendTests": 75, "HostilePathCutTests": 65, "StationQueryTests": 65, "HostileInterferenceTests": 60, "DetectorNoiseShapeTests": 60,
    "LinkAddressStationTests": 60, "ReceiveWindowTests": 55,
}


def share(classes, shards):
    """The classes of each shard: the slowest first, each to the shard with the least so far."""
    out = [[] for _ in range(shards)]
    load = [0] * shards
    for name in sorted(classes, key=lambda c: (-SECONDS.get(c.rsplit(".", 1)[-1], DEFAULT), c)):
        to = load.index(min(load))
        out[to].append(name)
        load[to] += SECONDS.get(name.rsplit(".", 1)[-1], DEFAULT)
    return out


def main():
    exe, shard, shards = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
    listed = subprocess.run([exe, "-list", "classes"], check=True, capture_output=True, text=True).stdout
    classes = sorted({line.strip() for line in listed.splitlines() if line.strip().startswith("M0LTE.OfdmFm.Tests.")})
    if len(classes) < 100:
        sys.exit(f"only {len(classes)} test classes listed: the listing has changed")
    print(" ".join(f"-class {name}" for name in share(classes, shards)[shard]))


if __name__ == "__main__":
    main()
