# TwitchFishes

TwitchFishes is a Unity aquarium overlay. Viewers get a fish when they chat, and their fish leave after 15 minutes of inactivity.

## Run the aquarium

1. Add the project folder in Unity Hub and open it with [Unity 6000.3.5f2](https://unity.com/releases/editor/whats-new/6000.3.5f2).
2. Open `Assets/Scenes/SampleScene.unity` and enter Play mode. The same scene is enabled for standalone builds.
3. Press **F2** in the Game view or standalone player to open **TwitchFishes Controls** in your browser. Use **Add demo fish** and **Drop food** there to try the aquarium offline.

## Capture the overlay in OBS

Launch the standalone player and add a **Game Capture** source in OBS. Set the mode to **Capture specific window**, select the **TwitchFishes** aquarium window, and add a **Chroma Key** filter in the same color as the aquarium background (green by default). The aquarium window contains only the keyed output and on-stream effects. Open the browser dashboard with **F2** whenever you need to adjust chat, rewards, or aquarium actions. [OBS Game Capture guide](https://obsproject.com/kb/game-capture-source)

The controls run on your own computer and are available while TwitchFishes is open. Demo and reward preview buttons deliberately run their actions in the captured aquarium.

To change the background, choose **Green**, **Blue**, or **Magenta** under **Background color** in the dashboard's **OBS capture** card, then pick the same color in the OBS Chroma Key filter. Anything close to the key color turns transparent, so pick a color your avatar and fish don't use.

## Change the fish size

Drag **Fish size** in the dashboard's **Aquarium** card. It applies to every fish straight away, from 30% to 150% of the original size, and new fish use the setting too. Names keep the same size, so they stay readable.

## Show your avatar

The avatar is a picture of you that switches to its talking image while you speak.

1. In the dashboard's **Avatar** card, choose **Add look**.
2. Give the look a **Mouth closed** PNG. **Talking**, **Blink**, and **Talking + blink** images are optional. Export every image at the same size with a transparent background. You can drop a PNG on a slot or choose **Choose PNG**.
3. Choose **Use** to show the look on stream. Switch looks the same way at any time.
4. Drag the avatar in the aquarium window to move it, and scroll over it to resize it. **Size**, **Mirror**, **Show avatar**, and **Reset position and size** are also in the dashboard.
5. Under **Microphone**, pick your input. Watch the meter while you're quiet, then set **Talking threshold** just above that level. **Mouth stays open for** keeps the talking image up between words, and **Hop when I start talking** adds a small bounce. A look with a blink image blinks every few seconds.

Windows must allow desktop apps to use the microphone (**Settings → Privacy → Microphone**). Looks and avatar settings are saved in Unity's persistent data folder, in `overlay-settings.json` and the `avatar` folder.

## Celebrate follows, subs, and raids

When you're signed in with **Connect with Twitch**, the aquarium celebrates new followers, subs, resubs, gift subs, and raids:

| Event | Celebration |
| --- | --- |
| Follow | A banner, a burst of bubbles, and every fish leaps out of the water. The follower's fish joins the tank. Several follows in a row share one celebration. |
| Sub, resub, or gift subs | A banner, a disco ball with lasers and light spots, confetti, fish in disco colors, and every fish swimming in a carousel. The subscriber's or gifter's fish joins the tank and leaps. |
| Raid | A banner, the disco show and confetti, and a school of raider fish dropping in behind a leader named after the raiding channel (up to 30 fish). The raiders swim together for 45 seconds, then pop away. |

Celebrations play one at a time. Every effect is drawn in solid colors that avoid the chroma key color, so nothing turns see-through in OBS.

In the dashboard's **Celebrations and sounds** card you can turn each type on or off and try it with **Test follow**, **Test sub**, **Test gift**, or **Test raid**. Give each type a sound with **Choose sound**, or drop an MP3, OGG, or WAV file (up to 25 MB) on its row. A celebration lasts as long as its sound, within limits: follows 4–10 seconds, subs 8–20 seconds, and raids 12–30 seconds. Longer sounds fade out at the end.

Follow and sub alerts need Twitch permissions added in this version. If you signed in before, choose **Disconnect Twitch**, then **Connect with Twitch** again and approve the new access. Raid alerts work without extra permissions. Manual broadcaster tokens need `moderator:read:followers` and `channel:read:subscriptions` for follows and subs.

## Hear chat

TwitchFishes plays a short blip for each chat message. In **Celebrations and sounds**, turn **Chat blip** on or off, set its volume, replace it with your own sound, or choose **No blip for my own messages**.

All sounds play from the TwitchFishes window. OBS puts them on stream when it captures that window's audio or your desktop audio.

## Connect with Twitch

1. Once per installation, register an application in the Twitch Developer Console. Choose Client Type **Public** and enter `http://localhost` as its redirect URL. Copy the app’s **Client ID** into **One-time Twitch app setup** in the browser dashboard. [Twitch app setup](https://github.com/twitchdev/drops-csharp-sample#configuration)
2. Choose **Connect with Twitch**, then **Authorize on Twitch**. Approve access using your broadcaster account. TwitchFishes connects chat and Channel Points rewards for that account. The access token goes directly to the app. [Twitch device authorization](https://dev.twitch.tv/docs/authentication/getting-tokens-oauth/#device-code-grant-flow)
3. Choose **Remember sign-in on this device** before signing in if you want it to reconnect the next time you launch. On Windows, TwitchFishes protects the saved session with Windows user-account encryption. The app renews the session while it is running. Other desktop platforms keep the sign-in for the running session.

Use **Disconnect Twitch** to end the guided sign-in and remove its locally saved session. TwitchFishes keeps the public Client ID for the next sign-in.

### Manual tokens for a separate chat account

The browser dashboard still has **Use a chat token manually** and **Use a broadcaster token manually** for separate accounts. A chat token needs `chat:read`. A rewards token must come from the broadcaster and needs `channel:read:redemptions`. Both raw tokens and tokens prefixed with `oauth:` work.

The game saves the channel and chat account under Unity's persistent data folder. **Remember token locally** opts in to storing the token as plain text in the local `twitch-settings.json` file and reconnecting at launch. **Disconnect** turns off startup reconnect. The token field is masked.

An existing untracked `Assets/StreamingAssets/config.txt` with `channel`, `nick`, and `oauth` still works when there is no saved settings file. Move that file out of `StreamingAssets` before distributing a build because Unity copies that folder into the player.

## Set up Channel Points rewards

1. In the Twitch Creator Dashboard, open **Viewer Rewards → Channel Points → Manage Rewards**. Create a custom reward and set its title and point cost. For example, create **Feed the Fish**. [Twitch creator guide](https://help.twitch.tv/s/article/channel-points-guide)
2. Sign in to TwitchFishes as the broadcaster. The browser dashboard loads the custom rewards for your channel.
3. Select the reward in the list and choose **Join aquarium**, **Drop food**, **Show top fish**, or **Call dolphin**. Choose **No action** to remove a mapping. The list shows the point cost and availability for each custom reward.
4. Use **Preview** to try the action locally. **Refresh list** brings in rewards you create or edit on Twitch. The bottom of the panel shows the latest redemption.

Reward mappings are saved per channel and reward ID. For a manual rewards connection, **Remember broadcaster token locally** stores that token as plain text on this device and starts listening on launch. Use **Stop** to turn off the manual reward listener and its startup reconnect. Manage the Twitch redemption queue from the Creator Dashboard.

## Chat commands

| Command | What it does |
| --- | --- |
| `!food` | Drops a pellet. The fish that eats it earns one point. |
| `!topfish` | Shows the five highest scores for five seconds. |
| `!dolphin` | Sends a dolphin after a swimming fish. The fish loses 25 points and respawns after three seconds. The dolphin has a 60-second cooldown. |

Commands are case-insensitive. Scores last for the current session and reset when you switch channels.
