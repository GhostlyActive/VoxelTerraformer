# VoxelTerraformer

A voxel engine written in C#, with five small games built on top of it. The whole world can be dug up, built on and reshaped, as hard-edged blocks or as smooth terrain.

<p align="center">
  <img src="Screenshots/demo.gif" width="640" alt="A landscape made of blocks turns into smooth hills, and a hole is dug into one of them. Then a flight through a solar system, past moons and up to a green planet with a crater."><br>
  Watch the <a href="https://www.youtube.com/watch?v=vWNqucjytic">video</a> on YouTube
</p>

The project started in January 2026 as an experiment with voxel terrain. It grew into a playground for different ways of storing, drawing and editing a world. No finished engine like Unity or Unreal is used here. The library [raylib](https://www.raylib.com/) opens the window and passes the triangles to the graphics card, and the rest is part of this repository.

[Try it](#try-it) · [The games](#the-games) · [Three voxel modes](#three-voxel-modes) · [How it stays fast](#how-it-stays-fast) · [Controls](#controls) · [Adding a game](#adding-a-game) · [Code overview](#code-overview)


## Try it

**Download:** The [releases page](https://github.com/GhostlyActive/VoxelTerraformer/releases) has a zip file for Windows, Linux and macOS (Apple chip). Unpack it and start `Terraformer`. You do not have to install anything else. The files are not signed, so Windows and macOS show a warning at the first start.

**From source:** Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run this command in the project folder:

```bash
dotnet run -c Release --project Terraformer.csproj
```

The program starts with the game *Free Walk*. Press `ESC` and choose *Games* to switch to another one.


## The games

<table>
  <tr>
    <td width="40%"><img src="Screenshots/Free_Walk.jpg" width="320" alt="A wide landscape of blocks with hills, rock towers and deep blue canyons"></td>
    <td><b>Free Walk</b><br>The sandbox, without a goal and without enemies. Build, dig, switch between the voxel modes and fly over the mountains with a jetpack. The world is 256 blocks high, and tunnels run through the rock.</td>
  </tr>
  <tr>
    <td width="40%"><img src="Screenshots/Rocket_Storm.jpg" width="320" alt="Rockets with trails of smoke fall from the sky, and an explosion lights up a crater"></td>
    <td><b>Rocket Storm</b><br>Survive waves of rockets. Every hit tears a crater into the ground, so dig a hole and take cover. Some rockets split in the air, some follow you, and the heaviest ones leave a crater twice as wide. You can shoot them down with the flak. The ten best results are saved.</td>
  </tr>
  <tr>
    <td width="40%"><img src="Screenshots/Solar_System.jpg" width="320" alt="A green planet made of small cubes, with a deep crater that shows the brown core. Moons and other planets around it."></td>
    <td><b>Solar System</b><br>Fly between six planets that are about two to four kilometers wide, with moons, a ring and an asteroid belt. There is no up and down, and every planet attracts your ship. You can land on the planets, or shoot holes into them. Two of them have a core of magma. If you hit it, the planet explodes.</td>
  </tr>
  <tr>
    <td width="40%"><img src="Screenshots/Cave_Dive.jpg" width="320" alt="A dark cave in the light of a lantern. Blue crystals glow on the walls, and lamps light up a corner."></td>
    <td><b>Cave Dive</b><br>Explore dark tunnels with a lantern. Dig your way through the rock, and leave lamps behind so that you find the way back. Glowing crystals grow on the walls. Dig them out to collect them.</td>
  </tr>
  <tr>
    <td width="40%"><img src="Screenshots/Instant_Camera.jpg" width="320" alt="A tilted photo of a stone arch is held up in front of a tree"></td>
    <td><b>Instant Camera</b><br>Take a photo of the world, and put it down somewhere else. Whatever the photo shows becomes real there. The world is a city a bit like Los Angeles, with skyscrapers, houses with palms and pools, a beach, wooded hills and snowy mountains. Every game starts at a random place in it, quite often at one of its sights: the white letters and the observatory on the hill, the pier with its big wheel, the film studio whose street is only house fronts, the stadium, the harbour with its cranes and a container ship, the river in its concrete bed under arched bridges, or the freeway that crosses the basin on stilts south of downtown: from a tunnel in the eastern hills over the river and past the stadium, to where it simply ends, unfinished, short of the ocean. You can ride the big wheel: step into a gondola as it passes. An airship, helicopters, gulls and an airliner are in the sky, and the camera takes them like anything else: a photo that shows most of one puts it down flying, and it climbs over what is in its way. `N` turns the day into night: the windows and the lamps of the city come on, and a car you drive has its headlights on the road. A photo held almost straight is put down straight, block on block and on the ground that is there, so a street can be carried on without a step. A photo you have put down can still be moved block by block or taken back, and five photos fit in your pocket. Cars drive through the streets and go round what lies in their way, and a car in a photo drives on where you put the photo down, as long as the photo shows its engine and its wheels. The camera can also cut out instead of copy: then the photo takes what it shows with it, and a hole is left where it was. Whatever a cut leaves without a hold falls: the top of a tower whose middle you took, the crown of a palm without its trunk, the half of the airship you left in the sky. A photo you put down where it touches nothing falls too, until it lies on something. Bits of a few blocks do not fall, they crumble, and so does what is too far off to be seen falling: a dozen pieces a cut is what comes down. You can get into any car and drive it yourself, and a photo you put down in front of it is a ramp a moment later: held tilted, it goes down so that the street it shows begins on the ground, and the car gets onto it. A crash dents the car where it hit, and a hard one can cost it a wheel or the engine. The idea comes from the game <i>Viewfinder</i>.</td>
  </tr>
</table>

<p align="center">
  <img src="Screenshots/Instant_Camera_Steps.png" alt="Three steps. 1: a stone arch on a meadow, with the camera in the hand. 2: the photo of the arch is held up at an angle in front of a tree. 3: the arch stands there, tilted exactly like the photo, and the part of the tree behind the photo is gone."><br>
  <sub>Instant Camera: whatever stood behind the photo makes way for it</sub>
</p>


## Three voxel modes

<p align="center">
  <img src="Screenshots/Voxel_Modes.png" alt="The same wall three times. 1: a wall with a window, made of large blocks. 2: a round piece is cut out of the wall, and a ball of small cubes lies in front of it. 3: the same wall and the same ball with a smooth, rounded surface."><br>
  <sub>The same place in all three modes. Nothing is changed between the second and the third picture.</sub>
</p>

In Free Walk, the `V` key switches between three ways of working with the same world:

- **Blocks:** One click removes or places a whole block.
- **Sculpt:** A round brush works with much smaller cubes. 8 × 8 × 8 of them fit into one block.
- **Smooth:** The same brush, but the surface is rounded.

Switching does not change the world itself. Nothing gets lost, and you can go back at any time. A colored ring runs from the player across the terrain and shows how far the new look has come.

**How can the same data have hard edges and be smooth?** For every block that was edited with the brush, the engine stores 512 small cells. Each cell has a value from 0 (empty) to 255 (full). In the modes Blocks and Sculpt, every cell that is at least half full is drawn as a small cube. In the mode Smooth, the values are first averaged with their neighbors. Then an algorithm called [marching cubes](https://en.wikipedia.org/wiki/Marching_cubes) finds the places where the average crosses the middle, and puts the surface exactly there.


## How it stays fast

The world has no edge. It is divided into columns of 32 × 32 blocks, called chunks. About 3,200 of them are loaded around the player, which is a radius of one kilometer. While you walk, new chunks are added in front of you and old ones are removed behind you.

<p align="center">
  <img src="Screenshots/Level_of_Detail.png" alt="On the left a round map of the world with the player in the middle and rings at 256 and 768 meters. On the right the same hill three times: with blocks of 1 meter near the player, with blocks of 2 meters further away, and with blocks of 4 meters in the distance."><br>
  <sub>The further away the terrain is, the larger its blocks are</sub>
</p>

- **Larger blocks in the distance:** Nobody can see single blocks from far away. This is why they are combined, as shown in the picture. At the start, 5.5 million triangles are enough for everything within one kilometer. Without this, it would be 26.9 million.
- **No memory for empty space:** Every chunk is divided into 8 layers. A layer that only contains air or only contains rock is stored as a single number. At the start, the world takes up 205 MB instead of 802 MB.
- **Only visible faces:** Two blocks next to each other hide the faces between them, so these are left out. Neighboring faces that look the same are merged into one large rectangle.
- **Work in the background:** Terrain and triangles are calculated on several processor cores while the game continues. Your own changes always go first, so you see them almost immediately.


## Controls

### In every game

| Key   | What it does                                                            |
| ----- | ----------------------------------------------------------------------- |
| `ESC` | Menu with the games, the settings, saving and loading                   |
| `M`   | Values to play with, such as speed, gravity, brush, fog and clouds      |
| `K`   | Record a video to the desktop. This needs [ffmpeg](https://ffmpeg.org/) |
| `F3`  | Frame rate and other measurements                                       |

### On foot

| Key                    | What it does                                                            |
| ---------------------- | ----------------------------------------------------------------------- |
| `W` `A` `S` `D`, mouse | Walk and look around                                                    |
| `Shift`                | Run                                                                     |
| `Space`                | Jump. Hold it in the air for the jetpack (Free Walk and Instant Camera) |
| Left mouse button      | Dig. Hold it in the modes Sculpt and Smooth                             |
| Right mouse button     | Build. In Cave Dive, it places a lamp                                   |
| Mouse wheel            | How far you can reach                                                   |
| `Ctrl` and mouse wheel | Size of the brush                                                       |
| `V`                    | Switch the voxel mode (Free Walk)                                       |
| `G`                    | Fly without limits, also through walls (Free Walk and Instant Camera)   |
| `Z` and `U`            | Move the sun                                                            |
| `F`                    | Fire the flak (Rocket Storm)                                            |
| `R`                    | Start again after the end (Rocket Storm)                                |

### In the spaceship

| Key                    | What it does                             |
| ---------------------- | ---------------------------------------- |
| `W` `A` `S` `D`, mouse | Fly and steer                            |
| `Space` and `Ctrl`     | Fly up and down                          |
| `Q` and `E`            | Roll                                     |
| `Shift`                | Boost                                    |
| `F`                    | Stop the ship                            |
| Left mouse button      | Hold it to charge a shot, let go to fire |

### With the instant camera

| Key                             | What it does                                                                                     |
| ------------------------------- | ------------------------------------------------------------------------------------------------ |
| Left mouse button               | Hold it to look through the camera, let go to take the photo                                     |
| Right mouse button              | Raise the photo, or lower it again                                                               |
| Left mouse button, photo raised | Put the photo down                                                                               |
| `Q` and `E`                     | Turn the raised photo                                                                            |
| `F`                             | Snapping on or off: put photos down straight and on the ground, or as held                       |
| `X`                             | Cut out or copy: the photo takes what it shows with it and leaves a hole, or leaves it there     |
| Arrow keys                      | Move the photo you just put down by one block; with `Shift`, up and down move it away and closer |
| `R`                             | Take the photo you just put down back into your hand, or put back what the last photo cut out    |
| `1` to `5`, or `Tab`            | Choose which photo from your pocket is in your hand                                              |
| Mouse wheel                     | How deep the photo reaches into the world, up to a kilometre                                     |
| `E`                             | Get into the car next to you, or out of the one you are driving                                  |
| `W` `A` `S` `D`, in a car       | Drive: throttle, brake and then reverse, and steer                                               |
| `Space`, in a car               | Handbrake                                                                                        |
| `C`, in a car                   | Look from behind the car, or from its roof                                                       |
| `T`                             | Go to another random place in the city                                                           |
| `N`                             | Night, and day again                                                                             |
| `H`                             | Show all keys, and which of them work at the moment                                              |

The line at the top of the screen names what can be done right now, and next to your photos you see what the camera is set to.

The letters are those of an American keyboard. On a German one, `Y` and `Z` are swapped.

Free Walk and Cave Dive can be saved in the menu. If you do not load a saved world, the game always starts with a new one. The settings also contain the resolution, the view distance and an effect that makes the world look like a miniature.


## Adding a game

Every game is a folder under `Games/` with its own small project. The games only know the engine and not each other.

1. Create the file `Games/MyGame/MyGame.csproj` with this single line:

   ```xml
   <Project Sdk="Microsoft.NET.Sdk"></Project>
   ```

2. Write a class that inherits from `Game`, and give it a name with an attribute:

   ```csharp
   [GameDefinition("MyGame", "My Game", "One-line description")]
   public sealed class MyGame : Game { ... }
   ```

The game then appears in the menu on its own. What the engine provides for it is described in [`Games/README.md`](Games/README.md). [`FreeWalkGame.cs`](Games/FreeWalk/Scripts/FreeWalkGame.cs) shows how little code a game needs.


## Code overview

| Folder                                | Content                                                                            |
| ------------------------------------- | ---------------------------------------------------------------------------------- |
| [`Engine/World`](Engine/World)         | Chunks, the cells of edited blocks, generating the terrain, saving and loading     |
| [`Engine/Rendering`](Engine/Rendering) | From blocks to triangles, levels of detail, light, sky and clouds                  |
| [`Engine/Scenes`](Engine/Scenes)       | A complete world for a game, with player, sun and particles                        |
| [`Engine/Input`](Engine/Input)         | Walking, jumping, collisions and flying                                            |
| [`Engine/UI`](Engine/UI)               | Menus and displays                                                                 |
| [`Engine/Audio`](Engine/Audio)         | Sounds. They are calculated by the program if there is no sound file               |
| [`Games`](Games)                       | The five games                                                                     |
| [`Tests`](Tests)                       | Tests for the parts of the engine that work without a window                       |
| [`Program.cs`](Program.cs)             | The start of the program, which looks for the games                                |

Run the tests with:

```bash
dotnet test Tests/Tests.csproj
```


## License

The project is released under the [MIT License](LICENSE). It uses [raylib](https://github.com/raysan5/raylib) through [Raylib-cs](https://github.com/raylib-cs/raylib-cs), both under the zlib license. The tables for marching cubes follow the description by [Paul Bourke](https://paulbourke.net/geometry/polygonise/).
