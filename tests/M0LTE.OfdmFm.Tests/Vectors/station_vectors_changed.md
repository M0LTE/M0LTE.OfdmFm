# The station vectors are no longer the prototype's in every entry

23 December 2026, M0LTE.OfdmFm#158.

`station_function_vectors.json` and `station_scenarios.json` were made by the prototype and pinned this library to it. Two rule changes that the prototype does not have now change some of the answers, deliberately:

- **Dead carriers count as nothing.** Below the bits table's first point (-10 dB) a carrier's bits fall in step with its signal, where the prototype held every carrier at the table's first entry (about a tenth of a bit) however weak. A margin is how far a path could fall before a format stops holding, and at that point many carriers are under -10 dB even on a healthy path, so margins fall on most profiles.
- **The header must hold too.** A station recommends a format only if its opening carries the header with 3 dB in hand. It touches the station's rules only, not the functions pinned here, and changes none of the recorded scenarios.

What moved, all of it listed entry by entry in `station_vectors_changed.txt`:

- 1632 of the 8280 margins, on 160 of the 207 profiles. Every one fell; none rose. The median fall is 0.6 dB; 590 fall more than 1 dB, 141 more than 3 dB and 12 more than 6 dB.
- 13 of the 1656 recommendations, each to a slightly slower format: four on weak, falling profiles and nine on the one profile with 167 carriers at nothing.
- One entry of the ceiling checks (`extra`), on that same profile.
- Nothing in the recorded scenarios. For a day one call of one of them (`one_kilohertz_band_bottom_rungs`, call 23) named the first-contact format where the prototype named format 224: the header rule refused slow formats that open just as first contact does. Since 24 December 2026 it does not, and the answer is the prototype's again.

The prototype's files are kept unchanged as `station_function_vectors.prototype.json` and `station_scenarios.prototype.json`. They are history: nothing is pinned to them any more except `PinnedVectorChangeTests`, which proves that the files in use differ from them only in the listed entries, each by the amount listed, margins only downward and recommendations only to a slower format. To change a vector again, change the list with it and say why here.
