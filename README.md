# Easy Buttons

A Wobbly Life mod: press the red buttons with **F** instead of grabbing them.

In the normal game you press a red button by reaching out and grabbing it, which can take a few tries with wobbly arms. With this mod, walk up to a button and press F (Y on a controller), the same key that gets you into a car. An outline shows which button F will press.

It's on whenever it's installed. There are no settings.

## Install

Install it with [CWAN](https://github.com/Wobbly-CWAN/CWAN), the Wobbly Life mod manager. It brings BepInEx and [ModdingToolkit](https://github.com/Wobbly-CWAN/ModdingToolkit) along.

By hand: install BepInEx 5 and ModdingToolkit 0.4.8 or later, then unzip the release so you get `BepInEx/plugins/EasyButtons/EasyButtons.dll`.

## How it works

- Stand right at a red button. It gets a yellow outline (the yellow of a selected button in the game's menus) and the game shows its own prompt, with your interact key (F, Y on a controller, or whatever you've remapped it to).
- Press it, and the button is pressed just as if you'd grabbed it. Like a grabbed button, it then waits 2 seconds before it can be pressed again; the outline comes back when it's ready.
- Grabbing still works too.
- **Buttons on cars:** right at the button, F presses it. Take a couple of steps to the side and F gets you into the car, as usual. Go by the outline: no outline, no button.
- **Split-screen:** each player gets their own outline, in their own view, and presses with their own controls.
- A button a mission has switched off (it would do nothing yet) doesn't get the outline.

## Online

Tested on two PCs across all host/guest combinations (both modded, host-only, guest-only, vanilla host/guest, split-screen guests, and mixed versions). Only you need the mod; nobody else in the game has to have it, the host included.

- As the host, or playing offline, F presses a button exactly like a hand does.
- As a guest, F asks the host's game to press the button, so everyone sees it pressed.
- If the host has Easy Buttons 1.0.2+ too, a guest's F press works exactly like a grab: the host checks the button is ready and knows which player pressed it (including split-screen player 2+).
- If the host doesn't have it, two players pressing the same button within 2 seconds can switch it straight back. And the CEO office button, which needs to know who pressed it, doesn't offer F to guests there: grab that one.

## Removing the mod

The mod saves nothing. Remove it and the buttons work as in the normal game.

## Limits

- F can't press a button from a seat: there, F gets you out.
- For game 0.9.6.5 to 1.2. If a game update changes the buttons, the mod switches itself off, says so in the BepInEx log, and buttons work as in the normal game.
