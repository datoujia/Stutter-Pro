"""Generate a small 4K mania .osu file for testing the importer."""
import random

random.seed(11)

BPM = 180.0
BEAT = 60000.0 / BPM          # 333.333...
START = 1000
NOTES = 240                   # 1/4 notes -> 60 beats

lines = []
lines.append("osu file format v14")
lines.append("")
lines.append("[General]")
lines.append("AudioFilename: audio.mp3")
lines.append("AudioLeadIn: 0")
lines.append("PreviewTime: 30000")
lines.append("Countdown: 0")
lines.append("SampleSet: Soft")
lines.append("StackLeniency: 0.7")
lines.append("Mode: 3")
lines.append("LetterboxInBreaks: 0")
lines.append("SpecialStyle: 0")
lines.append("WidescreenStoryboard: 1")
lines.append("")
lines.append("[Editor]")
lines.append("DistanceSpacing: 4")
lines.append("BeatDivisor: 4")
lines.append("GridSize: 32")
lines.append("TimelineZoom: 1")
lines.append("")
lines.append("[Metadata]")
lines.append("Title:Test Song")
lines.append("TitleUnicode:Test Song")
lines.append("Artist:Test Artist")
lines.append("ArtistUnicode:Test Artist")
lines.append("Creator:test")
lines.append("Version:4K Insane")
lines.append("Source:")
lines.append("Tags:test")
lines.append("BeatmapID:0")
lines.append("BeatmapSetID:-1")
lines.append("")
lines.append("[Difficulty]")
lines.append("HPDrainRate:8")
lines.append("CircleSize:4")
lines.append("OverallDifficulty:8")
lines.append("ApproachRate:9")
lines.append("SliderMultiplier:1.4")
lines.append("SliderTickRate:1")
lines.append("")
lines.append("[Events]")
lines.append("//Background and Video events")
lines.append("")
lines.append("[TimingPoints]")
lines.append("%d,%s,4,2,0,70,1,0" % (START, ("%.12f" % BEAT)))
# a few inherited points (SV lines) to make sure they are ignored
for i in range(4):
    t = START + int(BEAT * 16 * (i + 1))
    lines.append("%d,-50,4,2,0,70,0,0" % t)
lines.append("")
lines.append("[HitObjects]")

X = [64, 192, 320, 448]
t = START
for i in range(NOTES):
    col = random.randrange(4)
    lines.append("%d,192,%d,1,0,0:0:0:0:" % (X[col], t))
    # occasional chord
    if i % 8 == 3:
        col2 = (col + 2) % 4
        lines.append("%d,192,%d,1,0,0:0:0:0:" % (X[col2], t))
    # occasional hold note (type 128) - importer should take the head only
    if i % 24 == 10:
        lines.append("%d,192,%d,128,0,%d:0:0:0:0:" % (X[(col + 1) % 4], t + 40, t + 40 + int(BEAT)))
    t += int(round(BEAT / 4))

from pathlib import Path

with open(Path(__file__).with_name("sample_4k.osu"), "w", encoding="utf-8") as f:
    f.write("\n".join(lines) + "\n")

print("notes written:", len(lines) - 1)
print("last time:", t)
