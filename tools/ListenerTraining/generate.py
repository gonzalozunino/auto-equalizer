"""Build synthetic English listener requests. No user text or network access."""
from pathlib import Path
from random import Random
import re

rng = Random(1947)
root = Path(__file__).parent
rows = []
seen = set()
contexts = ("on headphones|in this mix|on my laptop|on this track|in this recording|"
            "during the hook|on my speakers|in the car|on this album|for this song|"
            "in this rock song|on my earbuds|during the solo|in this live version|"
            "in my playlist|on this jazz record|in this metal track|on this pop song").split("|")


def build(label, patterns, count=500):
    # Sample the base requests first, then context variants and a small typo slice.
    base = set()
    for pattern, choices in patterns:
        for phrase in choices.split("|"):
            for form in pattern.split("|"):
                base.add(form.replace("@", phrase))
    base = sorted(base)
    rng.shuffle(base)
    candidates = [(x, "base") for x in base]
    for _ in range(5):
        variants = []
        for x in base:
            y = x + " " + rng.choice(contexts)
            if rng.random() < .28:
                words = x.split()
                indices = [i for i, w in enumerate(words) if w.isalpha() and len(w) >= 5]
                if indices:
                    i = rng.choice(indices)
                    w = words[i]
                    j = rng.randrange(1, len(w)-2)
                    if w[j] != w[j+1]:
                        words[i] = w[:j] + w[j+1] + w[j] + w[j+2:]
                        y = " ".join(words)
                        variants.append((y, "typo"))
                        continue
            variants.append((y, "context"))
        rng.shuffle(variants)
        candidates.extend(variants)
    for text, kind in candidates:
        key = re.sub("[^a-z]", "", text)
        if key in seen:
            continue
        seen.add(key)
        rows.append((label, kind, text))
        count -= 1
        if not count:
            return
    raise ValueError(label)


bass = "the bass|the kick|the low end|the sub bass|the bass line|the bottom end|the low frequency punch|the kick drum"
voice = "the voice|the singer|the lead vocal|the singing|the main voice|the dialogue|the vocal track|the lead singer"
high = "the highs|the cymbals|the high frequencies|the high notes|the upper frequencies|the hi hats|the treble notes"
mix = "the music|the mix|the track|this song|the whole thing|the audio|the sound|this recording|the playback"
build("More bass", [
    ("@ feels weak|@ is too quiet|@ needs more power|@ is hard to hear|@ lacks weight|@ has almost disappeared|@ is a bit thin|@ needs to hit harder|@ sounds tiny", bass),
    ("boost @|bring up @|give @ more punch|make @ stronger|add some weight to @|let me hear more of @|turn @ up|bring back @|make @ louder", bass),
    ("more @|give me extra @|i need a bit more @|this needs more @|can i get more @", "bass|thump|low end|deep bass|punch down low|oomph|bass rumble|low end impact|sub bass|kick drum"),
    ("@", "make it bassier|bass boost|more bassy|extreme bass|heavier beats|i miss the bass|i can barely feel the drums|make the beat knock|more kick please|beefier lows|want a deeper bassline|the beat is missing its punch|bigger kicks|the bass is way too soft|make the drop hit harder|bring out the deep notes|where is the bass|bass up|my beats sound weak")])
build("Less bass", [
    ("@ is too strong|@ is too much|@ takes over|@ is overpowering|@ is way too loud|@ is drowning everything else out|@ sounds bloated|@ is ruining the balance|@ hits too hard|@ is out of control", bass),
    ("tone down @|cut @ a little|reduce @|tame @|pull @ back|turn @ down|ease up on @|lower @|make @ quieter", bass),
    ("less @|too much @|get rid of the excess @|there is too much @", "bass|low end|bass rumble|deep bass|thumping|boom|low frequency noise|bass pressure|sub bass"),
    ("@", "too bassy|less bassy|the beat is shaking everything|bass down|all that booming is annoying|the bass sounds blown up|can we lose the rumble|the kick is overpowering the vocals|the lows are too heavy|i only hear the bass|the bass masks the words|the kick is deafening|stop the bass from rattling|bass is way too fat|my sub is booming")])
build("Clearer vocals", [
    ("@ is too quiet|@ sounds distant|@ gets buried|@ is lost in the mix|@ is hard to hear|@ needs more presence|@ sounds muffled|@ hides behind the drums|@ feels much too far away|@ gets drowned out|@ is barely audible", voice),
    ("bring out @|make @ clearer|boost @|help me hear @|push @ forward|turn up @|give @ more presence|raise @|put @ up front", voice),
    ("i can't hear @|i struggle to understand @|i want to hear @ better|make @ easier to follow|i'm missing @", "the words|the singer|the vocals|the lyrics|the speech|what they are singing|the lead vocals|the spoken parts"),
    ("@", "more vocal clarity|vocals up|i lose the words|the lyrics are getting swallowed|stronger voices|a bit more singing|voices too low|i need to hear what he says|make the vocals pop|bring the voice closer|the band is louder than the singer|clearer dialogue|lift the vocals|lyrics are hard to catch")])
build("Softer vocals", [
    ("@ is too loud|@ is overpowering|@ is too close|@ stands out too much|@ is too far forward|@ is drowning out the band|@ dominates the music|@ is right in my face|@ needs to be softer|@ is much too strong", voice),
    ("turn down @|lower @|make @ quieter|move @ back|tone down @|soften @|give @ less presence|push @ into the background|reduce @ a bit|bring @ down", voice),
    ("less @|a little less @|i need less @|can i get less @", "singing|vocal presence|voice|lead vocal|dialogue|vocal volume"),
    ("@", "vocals down|the singer is blasting|back off the singing|voices are way too loud|the voices drown out the instruments|singer too strong|the vocals are shouting at me|too much voice|quieter vocals please|the voice takes over the song|i only hear the singer|the vocals are too prominent|the singers are louder than the band")])
build("More treble", [
    ("@ are dull|@ are too quiet|@ lack detail|@ need to sparkle|@ have disappeared|@ are too soft|@ are barely there|@ sound lifeless|@ feel muted|@ need some lift", high),
    ("boost @|brighten @|bring out @|turn up @|lift @|give @ more detail|make @ clearer|add some sparkle to @|let me hear @ better", high),
    ("more @|give it some @|i want extra @|add a little @|it needs more @", "sparkle|treble|air|brightness|top end|shine|high end detail|shimmer|crispness|brilliance"),
    ("@", "too dark|a brighter sound|make it crisp|turn the treble up|missing the high end|the top is flat|bring out the hi hat|dull treble|make the high end pop|brighter please|treble boost|the top end lacks life|more glimmer on top|sounds too dark|open up the highs|i miss the bright details")])
build("Softer highs", [
    ("@ are piercing|@ are too loud|@ sound harsh|@ are too sharp|@ hurt my ears|@ are too bright|@ are tiring|@ sound brittle|@ are shrill|@ are painful|@ sound screechy", high),
    ("soften @|tame @|lower @|turn down @|smooth out @|take the edge off @|bring down @|reduce @|make @ less harsh", high),
    ("less @|too much @|tone down the @|there is too much @", "treble|brightness|sizzle|harshness|top end|sharpness|sibilance|high end"),
    ("@", "too bright|make it darker|the esses sting|soften the s sounds|treble down|the singer's s sounds are sharp|smooth treble please|the top end hurts|shrill sound|too much hiss on the vocals|my ears get tired from the highs|the hats are painfully loud|less bite up top|the high end sounds like glass|the treble is unbearable")])
build("Warmer tone", [
    ("@ is too thin|@ sounds cold|@ sounds metallic|@ feels clinical|@ sounds tinny|@ needs warmth|@ sounds like a tiny radio|@ feels a little brittle|@ lacks body|@ is too sterile|@ feels icy|@ sounds like a tin can|@ needs more richness", mix),
    ("warm up @|give @ some body|make @ warmer|add some warmth to @|make @ less metallic|give @ a warmer tone|fatten up @|give @ more fullness", mix),
    ("more @|give me some @|add a bit of @|this needs more @", "warmth|body|richness|analog warmth|fullness|warm color|warm tone"),
    ("@", "warmer|make it cozy|less tinny|sounds like a phone|i want a mellow warm feel|give it a vinyl warmth|make it lush|less cold|a fuller sound|less clinical|stop it sounding so thin|like a warm old record|warmer please|thicker tone|sounds like a toy speaker")])
build("Less muddiness", [
    ("@ sounds muddy|@ feels cloudy|@ is muffled|@ sounds boxy|@ is congested|@ sounds like mush|@ is unclear|@ sounds underwater|@ lacks clarity|@ sounds woolly|@ feels hazy|@ sounds like it's behind a curtain|@ sounds like a mess", mix),
    ("clean up @|make @ less muddy|give @ more clarity|clear up @|remove the muddiness from @|make @ less boxy|make @ cleaner|remove the haze from @|make @ less muffled", mix),
    ("less @|reduce the @|too much @|get rid of the @", "mud|muddiness|boxiness|muffling|low mid buildup|mush|haze"),
    ("@", "cleaner|more clarity|everything runs together|there is a blanket over the speakers|the instruments blend into each other|clean sound|it sounds like a closed box|clearer please|make the mix transparent|too muddy|clear the mud|the song is a blur|i want a cleaner mix|it's like listening through a wall|the instruments are smearing together")])
build("Reject", [
    ("@ sounds fine|i like @|do not change @|leave @ alone|keep @ the same|how is @|don't touch @|what do you think of @|@ is perfect", bass+"|"+voice+"|"+mix),
    ("change the @|adjust the @|i want a different @|can you fix the @|tell me about the @", "volume|tempo|pitch|reverb|echo|balance|stereo width|compression|song|artist|preset|playlist|cover art|genre|soundstage|delay|microphone|device"),
    ("@", "better|nice|music|bass|vocals|treble|make it awesome|make it sound good|i need more energy|make it epic|more vibe|do something|normal please|i want rock|what song is this|play something else|find a good song|i like this|a concert sound|make it louder|skip this track|pause playback|reverse the song|speed it up|surround sound|make it wide|i want more stereo|the sound is broken|static noise|remove the vocals|mute the singer|isolate the drums|turn it off|i hear crackling|the cable is loose|fix bluetooth|only one side works|more bass and less bass|the kick is fine|remove the echo|no changes|make it fun|give me a new playlist|this is bad|the song keeps skipping|no bass boost|no more treble|what is eq|the left ear is quiet|more bass without touching anything else|change the key|how does this work|spotify is silent|remove background noise|i want 3d sound")], 1000)

assert len(rows) == len(seen) == 5000
rng.shuffle(rows)
(root / "train.tsv").write_text("".join("\t".join(row)+"\n" for row in rows), encoding="utf-8", newline="\n")
