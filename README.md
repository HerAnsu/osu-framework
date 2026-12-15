<p align="center">
  <img width="420" alt="osu!framework logo" src="assets/o!f Logo Large FC.svg">
</p>

# osu!framework

An optimized fork of [ppy/osu-framework](https://github.com/ppy/osu-framework) built for [HerAnsu/osu](https://github.com/HerAnsu/osu).

## What's optimized & fixed

- Lower input polling and dispatch latency.
- Lower audio latency and less mixing overhead.
- Cleaned up Veldrid renderer hot paths (draw nodes, vertex batches, FBOs, uniform buffers, masking, path/sprite math).
- Lighter GPU shaders (two-multiply Gaussian blur recurrence, solid-border fast path, fewer `pow`/`exp`/`sqrt` calls).

## Building & using with osu!

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download).

Standalone build:

```shell
git clone https://github.com/HerAnsu/osu-framework.git
cd osu-framework
dotnet build -c Release osu.Framework/osu.Framework.csproj
```

To build [HerAnsu/osu](https://github.com/HerAnsu/osu) against this framework, place both repos in the same parent folder and link them:

```shell
git clone https://github.com/HerAnsu/osu.git
git clone https://github.com/HerAnsu/osu-framework.git
cd osu

# Windows (PowerShell)
./UseLocalFramework.ps1
dotnet run -c Release --project osu.Desktop

# Linux / macOS
./UseLocalFramework.sh
dotnet run -c Release --project osu.Desktop
```

## Upstream & Licence

Forked from [ppy/osu-framework](https://github.com/ppy/osu-framework). Licensed under the [MIT licence](LICENCE). BASS audio library terms still apply for commercial use.
