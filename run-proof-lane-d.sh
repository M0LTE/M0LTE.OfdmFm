#!/bin/bash
# Lane D proof runs (packet-net/pdn-soundmodem#991 review). One test process at a time; every figure comes from Hostile.Say
# through SM_HOSTILE_OUT. Run from ~/lane-d.
set -u
cd /home/m0lte/lane-d/OfdmFm
export DOTNET_ROOT=/home/m0lte/.dotnet
export PATH=$DOTNET_ROOT:$PATH
export SM_MASK_GATE=1
out=/home/m0lte/lane-d/results
mkdir -p "$out"

run() {
  local name=$1
  shift
  rm -f "$out/$name.txt"
  SM_HOSTILE_OUT="$out/$name.txt" /home/m0lte/.dotnet/dotnet run -c Release --project tests/M0LTE.OfdmFm.Tests -- "$@" > "$out/$name.out" 2>&1
  local rc=$?
  echo "$name exit=$rc lines=$(wc -l < "$out/$name.txt" 2>/dev/null || echo 0)"
}

run baseline17 -maxThreads 2 \
  -class M0LTE.OfdmFm.Tests.LossBaselineImpulseTests \
  -class M0LTE.OfdmFm.Tests.LossBaselineFlutterTests \
  -class M0LTE.OfdmFm.Tests.LossBaselineStepAndSharedChannelTests \
  -class M0LTE.OfdmFm.Tests.LossBaselineMeasuredChannelTests

run unlike -maxThreads 2 \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioReceiverCutTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioNarrowChannelTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioKeyUpTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioDeafnessTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioReadingOneEndTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioWinchesterOneEndTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioTrialPairTests \
  -class M0LTE.OfdmFm.Tests.UnlikeRadioTrialShapedTests

run cap -maxThreads 4 -class "M0LTE.OfdmFm.Tests.CapProof*"

run corpus -maxThreads 2 -class M0LTE.OfdmFm.Tests.RealRadioCorpusTests

run widening -maxThreads 2 -class M0LTE.OfdmFm.Tests.WideningSwitchTests

run headersnr -maxThreads 1 -class M0LTE.OfdmFm.Tests.HeaderLowSnrTests

echo DONE
