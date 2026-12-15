<p align="center">
  <img width="420" alt="osu!framework logo" src="assets/o!f Logo Large FC.svg">
</p>

# osu!framework (HerAnsu fork)

Personal fork of [ppy/osu-framework](https://github.com/ppy/osu-framework) used by [HerAnsu/osu](https://github.com/HerAnsu/osu).

## Changes over upstream

- Input polling and dispatch latency reductions.
- Audio pipeline latency and mixing overhead reductions.
- Veldrid renderer hot-path cleanup (draw nodes, vertex batches, FBOs, uniform buffers, masking, path/sprite math).
- Fragment and vertex shader simplifications (Gaussian blur recurrence, solid-border fast path, fewer `pow`/`exp`/`sqrt` calls).

## Building

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download).

```shell
git clone https://github.com/HerAnsu/osu-framework.git
cd osu-framework
dotnet build -c Release osu.Framework/osu.Framework.csproj
```

To use it with [HerAnsu/osu](https://github.com/HerAnsu/osu), clone both repos into the same parent folder and run `UseLocalFramework.ps1` (Windows) or `UseLocalFramework.sh` (Linux/macOS) inside `osu/`.

## Upstream & Licence

Forked from [ppy/osu-framework](https://github.com/ppy/osu-framework). Licensed under the [MIT licence](LICENCE). BASS audio library terms still apply for commercial use.
