# Fragmentation

Crashes as they are. A craft that hits the ground breaks up from the parts that hit it: tanks are crushed, torn open
as they slide, split, leak and go up, and the wreck digs a scar into the ground and leaves a trail of its own torn
pieces. Parts from other mods break up as the game's own do.

![The same throw twice, a Kerbal X flung flat along the runway at 60 m/s, without Fragmentation (above) and with it (below), 1 and 3 seconds after it hits](src/Fragmentation/img/fragmentation-beside.jpg)

*The same throw without Fragmentation (above) and with it (below), 1 and 3 s after the Kerbal X hits the runway:
without it the whole craft bursts at once; with it the craft slides on, tearing apart, its tanks bursting behind it.*

![A Kerbal X flung flat along the runway touches down, grinds along it and tears apart, its tanks bursting behind it, burning pieces strewn down the runway under black smoke](src/Fragmentation/img/fragmentation-crash.gif)

For Kerbal Space Program 1.12.x. **Needs [Keystone](https://github.com/IshiakiZ/ksp-keystone) 0.11 or later**, a separate download
([on SpaceDock](https://spacedock.info/mod/4665/Keystone)): this mod does not load without it.
[Volumetric Explosions](https://github.com/IshiakiZ/ksp-volumetric-explosions) ([on SpaceDock](https://spacedock.info/mod/4669/Volumetric%20Explosions))
is not needed, but the leaks, the fires and the smoke of every piece are drawn only with it. From its 0.13, on Windows,
they go into its simulated air (see Good to know).

## What it does

* **Parts tear:** a blow crushes the end that hit, and a part dragged along the ground has its underside torn away
  panel by panel.
* **A wreck digs in** on soil and scrapes on paving. It does not bound along the ground or roll on like a wheel.
* **The ground is what the world has there** (0.3.0): a wreck skates far on snow and sinks deep in it, ploughs to a stop in
  sand, slides on ice as on glass, scrapes and sparks on bare rock, and raises white powder, pale sand or grey dust as it goes.
* **The earth is the ground's own colour** (0.8.0): a scar, its clods and the dust a wreck raises are coloured from the
  terrain where it is, as the game draws it there: brown under grass and about as light as the grass beside it, as ruts in a
  field look; the desert's own tan, the Mun's own grey.
* **Tanks split before they go up,** leaking and alight; what runs out stains the ground under them, and burns there
  as a pool where it is alight (0.3.0).
* **Nothing burns on without air to burn in** (0.8.0): where the air has no oxygen or is thinner than 5 kPa (Duna, Eve,
  the Mun, high over Kerbin), spilt fuel is not lit, a wreck burns only for the second and a half to four seconds that its
  own oxidiser lasts, and its pieces only if they are solid propellant's, which burns wherever it comes down.
* **Cockpits and pods too** (0.5.0): as strong as a capsule of their weight, not as the game's crash tolerance for them has
  it; crushed in, torn open or burst by their own fuel, they break up, and their crew with them, as the game kills a crew.
* **The pieces are the parts' own:** torn panels, rings out of torn tanks, engines' bells, and shreds of skin in the paint
  they tore from, white off a white tank and black off its bands.
* **Torn along their joins** (0.9.0): a tank's skin between its rings and down its seams, its domes whole; a fin's
  between its ribs and spars. Curved panels with straight edges, as welded tanks come apart, not jagged leaves.
* **What a burst throws keeps its speed** (0.8.0): the pieces of a tank going up carry on with all the speed the wreck
  had, the burst's kick on top, and a fast crash's wreckage lies spread over hundreds of metres, as a real one's does.
* **In orbit too:** a craft that clips another tears at what it hits.
* **What weapons and heat destroy breaks up too** (0.9.0, a setting): a part a BD Armory shell or missile destroys, or one
  that overheats, bursts from pressure or takes too many g, goes into its own torn panels and frames as a crashed part
  does, flung as hard as it went: a warhead's hardest, heat's gently. Needs the Volumetric Explosions in this download;
  with an older one, such parts leave that mod's own few torn patches, as before.
* **On the sea** (0.3.0): a part striking the water takes a blow from the water it throws up, broadside nearly as on soil,
  nose first far less; the pieces sink slowly.
* **Heard** (0.3.0): grinding by the force of the slide on paving, steel or soil, each blow's crunch or clang, metal
  tearing.
* **Mended on EVA** (0.9.0): a dented, holed or torn part can be repaired by a kerbal on EVA beside it (Repair in its
  menu), as the game's broken wheels and panels are: by an engineer with EVA Repair Kits, more kits and a more
  experienced engineer the worse it is (stars count in a career). With too few kits it is mended part of the way, the
  rest left for more; a part torn too far is past mending.
* **Kept** (0.3.0): the scars, craters and stains on the ground and the torn parts are in the save, there again after a
  quickload.
* **What burns goes by the game's clock in time warp** (0.8.0): pools of fuel and burning pieces warped past for hours
  have burnt out, and do not burn on afterwards as if a few seconds had gone by.
* **Wrecks seen out** (0.4.0, a setting): pieces you are watching go on sliding and tumbling further off than the game keeps
  them moving, and a crash's worst frames are shorter.
* **Mended on EVA:** an engineer outside with the game's EVA repair kits mends a torn, crushed or dented part from its
  menu, which says what it takes: from 1 kit for a small dent to 4 for a part torn half open, and in a career an
  engineer of as many stars (an engine, a cabin or a command part takes twice the kits and a star more). With fewer
  kits than it takes, a kerbal mends that share of it and can come back with more; past 60% of its skin gone, it is
  beyond mending.

## Install

Copy the `Fragmentation` folder from the download into your KSP's `GameData`, beside `Keystone`.

## Settings

In the Keystone window (the keystone button on the game's toolbar, or Alt-K; Option-K on a Mac): how far a wreck
slides, how tough parts are, how many pieces there may be and how long they stay, whether cabins break up too, whether
what weapons and heat destroy breaks up as well, and whether torn parts can be mended on EVA.
With Keystone 0.11.0, four finer details in its Advanced view: how many small bits of wreckage, how much earth and how
many sparks a crash throws, and how loud it is. [All of them](https://github.com/IshiakiZ/ksp-fragmentation/wiki/The-long-description#settings).

## Good to know

* A craft that touches down within its parts' crash tolerances is not hurt, as in the game. What water does is left
  to the game, but for the blow of the water on a part that strikes it.
* While a craft could hit something at speed, a mod that shows a part's crash tolerance will show a very large
  number: this mod is deciding what a blow does.
* With Volumetric Explosions 0.13 or later on Windows (Direct3D 11), its simulated air works the fire and smoke out as
  moving air, in windows: blocks of air it keeps round each explosion and round a rocket's exhaust. Outside them a
  burning pool and the wreck's fire are drawn as that mod's particles, and the pieces' smoke and a slide's dust are not
  drawn at all; the leaks are its particles everywhere. It makes no windows where the air is thinner than 1 kPa (the
  Mun, high up, in orbit). Where the
  simulated air does not run (on OpenGL, or a card too slow for it), all of it is particles, as with Volumetric
  Explosions 0.12.0.
* What a big crash costs, against the game's own crash, with Volumetric Explosions 0.13's simulated air (a Kerbal X cut at 4 s and falling back on its pad, an NVIDIA RTX 4080 SUPER at 1280 x 720, `high`, 2026-12-06): 46
  frames a second on average against 47 through the 33 s after, the slowest one per cent 14 against 14, the longest
  frame 129 ms against 128. The frame in which tanks break into pieces can be long: 290 and 350 ms when a Kerbal X's
  boosters broke into 4 and 5 pieces by the pad, 82 ms in a flight where they exploded whole.

## Works on

Windows 11 (Direct3D 11): made and tried there since 0.6.0; 0.7.0 played through on its release build, 0.8.0 run with
Volumetric Explosions' simulated air (an NVIDIA RTX 4080 SUPER at 1280 x 720; no laptop or other card tried). Mac: tried
up to 0.5.0; on OpenGL Volumetric Explosions draws the fire and smoke as particles, untried with this version. Linux:
never run.

**More:** [the long description](https://github.com/IshiakiZ/ksp-fragmentation/wiki/The-long-description) (everything in full, and what
was tried on each system) and the rest of the [wiki](https://github.com/IshiakiZ/ksp-fragmentation/wiki).

## Feedback

Keystone 0.12.0 or later has a **Send feedback** button in its window (at the foot of the list of mods, and **Feedback**
on this mod's page there) that sends a bug, an idea or a question straight to the author's inbox, with the mod's version
and, if you leave it ticked, your setup. Or open an issue here.

## Licence

[CC BY 4.0](LICENSE): use it, change it and pass it on as you like, as long as you credit Ishiaki and link back here.
