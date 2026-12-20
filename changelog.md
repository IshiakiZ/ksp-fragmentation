**Still a prerelease, and the main download.** Fragmentation 0.9.0 has run on few computers yet: one Windows PC with one graphics card here, and some players' since the prereleases of 2026-12-06. So it may still have bugs. It is the download SpaceDock gives and GitHub's latest release; if something goes wrong, say so on [its GitHub page](https://github.com/IshiakiZ/ksp-fragmentation/issues) or with Keystone's **Send feedback**. It is [0.8.0](https://github.com/IshiakiZ/ksp-fragmentation/releases/tag/v0.8.0) with what players asked for since: torn parts mended on EVA ([issue 1](https://github.com/IshiakiZ/ksp-fragmentation/issues/1)), parts destroyed by weapons and heat broken into their pieces, bullet holes, and craters their right size.

Install it by hand: copy the folder in the zip into GameData, over the one there. [Keystone 0.13.2](https://github.com/IshiakiZ/ksp-keystone/releases/tag/v0.13.2) offers it on the mod's page. Not on CKAN yet.

---

Needs Keystone 0.11.0 or later, as before. Parts destroyed by weapons and heat, and bullet holes, are told to it by
[Volumetric Explosions 0.14.3](https://github.com/IshiakiZ/ksp-volumetric-explosions/releases/tag/v0.14.3): with an
older one, or none, those parts go as before and BD Armory's rounds leave its own marks.

**New in 0.9.0:**

* **Torn parts mended on EVA** ([issue 1](https://github.com/IshiakiZ/ksp-fragmentation/issues/1)). A dent or a hole
  was for ever. Now an engineer outside with the game's EVA Repair Kits mends a part from its menu, and the button says
  what it takes before it is pressed: 1 to 4 kits by how hurt the part is and, where the game counts experience, an
  engineer with as many stars (an engine, a cabin or a command part twice the kits and a star more). Fewer kits mend
  that share of it, and the rest takes the kits still owed. Mended whole, the part's own model, mass and joints come
  back and its leaks stop. Past 60% of its skin gone it is beyond mending. Setting: **Mending on EVA**.
* **Parts destroyed by weapons and heat break into their pieces.** A part a BD Armory shell or missile destroys, or one
  that overheats, bursts or takes too many g, goes into its own torn panels and frames as a crashed part does, flung by
  how it went (a warhead's hardest, heat's gently). A 70 m one-part hull a weapon destroyed leaves 90% of itself in four
  or five crumpled lengths of 17 to 34 m; destroyed by heat, 72% in one charred piece. Setting: **Parts destroyed by
  weapons and heat**.
* **Torn along their joins.** A round part's skin tears in the bays between its rings and down its seams, its ends in
  petals; a flat part's between its ribs and spars. A tank comes apart in curved panels with straight edges and a dome
  whole, where it came apart in jagged leaves and ribbons.
* **Bullet holes.** Each BD Armory round that strikes a part holes it in its own skin: a clean hole going in with the
  paint knocked off round it, a rougher one going out, its petals bent the way the round went, and a dark hollow
  behind. BD Armory's decals are put away over a hole cut. Setting: **Bullet holes**.
* **Rounds through tanks.** What a tank holds slows a round or stops it (BD Armory reckons only the skin): fuel stops a
  rifle round within a metre. A round coming out of a tank's far wall under its liquid leaves a leak there, and a tank
  torn past its critical crack bursts: a 30 mm round bursts a full FL-T400, the 120 mm dart a full X200-32. Setting:
  **Rounds through tanks**.
* **Pieces glow as hot as their part was** as it broke (the game's own colour of its skin's heat), where every piece
  glowed 15 to 50% red at once. A burst tank's pieces keep their smoke trails.
* **Craters their right size.** Every crater was twice as wide as the Research page has it, and the earth thrown out
  round it near four times as much ground: a rocket's crash on grass laid brown rings of torn earth 10 to 26 m across
  round each part that struck. Now half that.
* **Ready for KSP Retooled,** not tried there: a piece going back to the pool leaves a still body's speed alone, which
  Unity 6 refuses.

Known: where many parts are destroyed in one frame, those past about 6 ms of work come apart in two pieces, and past
12 ms in bits alone, to keep the frame short. Where most of a part goes to small bits and no piece is beside it, its
mass goes with them. A part with only bullet holes takes one kit to mend however many holes it has, and a part mended
part way patches only its share of its holes, so a lone hole can stay until the next kit.

Made and tried on Windows (Direct3D 11).
