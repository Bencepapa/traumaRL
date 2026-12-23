# TraumaRL roadmap

## Movement and route finding

- Keep blue route previews and second-click confirmation on mouse and touchscreen.
- Route to known elevators and the escape pod. Stop at an adjacent tile and leave the interaction to the player.
- Keep movement interruptible by input, visible enemies, failed steps and scene changes. Continue through ordinary doors and locks the player can open.
- Approach visible stationary enemies without automatically attacking them.
- Check normal doors, locked doors, elevator approaches and interruptions during a full phone playthrough.

## Presentation

- Compare the optional pickup and active-threat markers against the [current color inventory](COLOR-PALETTE.md). Passive devices have no marker. Preserve the level palettes and the keycard-to-lock color match. Follow the original contrast hierarchy with dark walls, consistent muted cover and brighter interactive objects.

- Playtest optional connected walls and rotated door sprites in corridors and rooms at each zoom level.
- Pistol and rifle shots now have a moving trace and distinct soft and hard cover particles, with dust fading over 1.6 seconds. Extend the effect to shotgun spread and laser fire.
- Add short cues for EMP and stun before experimenting with idle animation. Keep tactical effects readable on a phone.
- Evaluate recorded or designed sound effects and a separate music setting. Check audibility and let players control both independently.

## Player onboarding

- Teach press-and-hold help on the first playable screen. Keep the same tips accessible from equipment and stats during the run.
- Prototype a short optional training room for movement, aiming and firing, and activating wetware. Teach attack and dodge while the player can see those stats change.

## Later gameplay experiments

- Playtest the Medical room layouts with grouped furniture and open paths before extending structured decoration placement to other levels.
- Add context to the expanded event log where a special room, level or event warrants it.
- Playtest destructible cover and interior shortcuts. Walls take 300 HP and hard cover takes 100 HP of base weapon damage. Ensure breaches leave critical lock-and-key routes intact.
- Revisit scoring, enemy variety, floor tiles and balancing after a complete playthrough.
