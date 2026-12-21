# TraumaRL színleltár

A táblázatok a jelenlegi kódban megadott alapszíneket mutatják. A látómező, a harci állapot és az egymásra rajzolt elemek módosíthatják a képernyőn látható színt.

## Pályák

| Szint | Faltípus | Alapszín |
| --- | --- | --- |
| Medical | Iris | SlateGray · #708090 |
| Lower Atrium, Storage | Brick | DarkSlateBlue · #483D8B |
| Science, Bridge | Line | MediumSeaGreen · #3CB371 |
| Flight deck | Cut | Sienna · #A0522D |
| Reactor | Security | SteelBlue · #4682B4 |
| Arcology | Bio | Firebrick · #B22222 |
| Commercial | Dip | DarkOliveGreen · #556B2F |
| Computer Core | Panel | Teal · #008080 |

A padló és a folyosó alapszíne Gray (#808080). A normál ajtó DarkGoldenrod (#B8860B). A színkódolt zár és a hozzá tartozó kártya a generáláskor közös színt kap. A berendezéseknél a gyakoribb alapok SandyBrown (blokkoló), DarkSlateGray (átjárható), Firebrick (roncs/maradvány), Khaki (csont) és Gold (kiemelt objektum). A már felfedezett, de pillanatnyilag nem látható terep és berendezés sötétebb.

## Felszedhető tárgyak

| Tárgyak | Alapszín |
| --- | --- |
| Ammo Pack, Shield Pack, Nano-repair kit | Lime |
| Naplók | LimeGreen |
| Kulcskártyák és küldetéstárgyak | Az adott zárhoz/küldetéshez rendelt szín |
| Pistol, Assault Rifle | HotPink |
| Heavy Pistol | DarkSlateGray |
| Shotgun, ShieldWare | Cyan |
| Heavy Shotgun, AimWare | Gold |
| Laser | Chartreuse |
| Heavy Laser | Magenta |
| Vibroblade | LawnGreen |
| Frag grenade | Red |
| EMP grenade | DodgerBlue |
| Siren grenade | MediumSpringGreen |
| BioWare, BoostWare, StealthWare | Silver |

## Lények és támadható eszközök

| Típus | Alapszín |
| --- | --- |
| Camera | PaleVioletRed · #DB7093 |
| Maint Bot, Explosive Barrel, Rolling Bomb | Gold |
| Rotating Turret | OrangeRed |
| Heavy Turret | Yellow |
| Patrol Bot, Patrol Bot (ranged), Heavy Bot (ranged) | SlateBlue |
| Alert Bot | GreenYellow |
| Swarmer | Cyan |
| Uber Swarmer | DeepPink |
| Servo, Warrior és Assault Cyborg (közelharc) | Red |
| Servo, Warrior és Assault Cyborg (távolsági) | Chartreuse |
| Captain | Magenta |

A kamera színét a saját osztálya rögzíti. Passzív, helyben álló, támadható eszköz. Bizonyos kamerákhoz a generátor küldetésnyomot rendelhet. A rózsaszínes árnyalatából ezt nem lehet megállapítani.

## Shroomarts eredeti színelve

Shroomarts leírása szerint a falak sötét tónusa háttérbe húzódik, a felszedhető tárgyak, lények és naplók világosabbak, a fedezéket adó berendezések pedig egységes színt kapnak. A cél, hogy a játékos gyorsan észrevegye a szobában a fontos elemeket.

A térképi prototípusban a puha és kemény fedezék közös, visszafogott színt kaphat. A különbséget a sprite, az Examine felirata és találatkor a részecskeeffektus mutathatja. A különböző falpaletták maradhatnak a szintek vizuális ismertetőjegyei.

## Hol ütköznek a mai jelölések?

- A Gold a passzívan induló Maint Bot, a robbanó hordó, a mozgó Rolling Bomb és több felszedhető tárgy színe is.
- A Cyan lehet Swarmer, Shotgun vagy ShieldWare. A Chartreuse lehet távolsági kiborg vagy Laser.
- A Heavy Pistol és egyes átjárható díszletek azonos sötét alapszínt használnak. A különbség kivehetősége a sprite-on és a kontraszton múlik.

Az olvashatóbb jelöléshez érdemes megtartani a szintpalettát és a kulcs–zár színpárokat. A felszedhető tárgyak kaphatnak egységes sarokjelet, a passzív eszközök tompább jelölést, az aktív veszélyek erős kontúrt. A szerepet kis formajel is jelölheti, hogy szín alapján ne kelljen találgatni.

Források a repóban: [pályagenerálás](RogueBasin/TraumaRL/TraumaWorldGenerator.cs), [terepszínek](RogueBasin/RogueBasin/StringEquivalent.cs), [berendezések](RogueBasin/RogueBasin/DecorationFeatureDetails.cs), [lényelhelyezés](RogueBasin/RogueBasin/MonsterPlacement.cs), [lények](RogueBasin/RogueBasin/Creatures), [tárgyak](RogueBasin/RogueBasin/Items).
