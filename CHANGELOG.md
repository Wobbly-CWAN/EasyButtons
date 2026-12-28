# Changelog

## 1.2.0 (2026-12-28)

- Open and close a vehicle's door or back while driving: press C (D-pad Left on a controller), the same key as in Helicopter Doors. The game shows the hint beside the other driving controls. It works in every vehicle with a red door button, and on the tractor's trailer from the tractor.
- In the flying car and the space ships with a door button it's V (D-pad Down), because the game uses C there for flying and landing gear.
- Settings, under Mods > All worlds > Easy Buttons: how close you have to be to press a button (0.6 to 3 m, 1.2 m as before), and a switch for the door key.

## 1.1.1 (2026-12-28)

- The F prompt shows from further away (1.2 m instead of 0.8 m). Next to a car's button, move a bit further to the side to get into the car.

## 1.1.0 (2026-12-23)

- Needs ModdingToolkit 0.4.8 or later. On the host, a guest's press is now checked through the toolkit's RPC guard (`ModRpc`) instead of a patch on the game's handler; it works the same.
- Also builds for PC Game Pass (BepInEx 6, IL2CPP), from the same source. Not in the CWAN catalog for Game Pass yet.

## 1.0.1

- The F prompt shows from further away (0.8 m instead of 0.6 m), so you don't have to bump into the button first. Next to a car's button, take a full step to the side to get into the car.

## 1.0.0

- Stand at a red button and press F (Y on a controller) to press it, instead of grabbing it with your arms. The button F would press gets a yellow outline, in the same colour as a selected button in the game's menus, and the game's own "Interact" prompt shows. No settings: it's on whenever it's installed.
- Right at a car's red button, F presses the button. Take one step to the side and F gets into the car as normal. No outline means F won't press it.
- Works for every split-screen player, each with their own outline. Each button keeps the game's 2-second wait between presses, and buttons a mission has switched off can't be pressed.
- Online, guests can use F too. If the host has the mod as well, the host checks each press like a grab. Not tested on two PCs yet.
- Needs ModdingToolkit 0.4.2 or later. For game 0.9.6.5 to 1.2.
