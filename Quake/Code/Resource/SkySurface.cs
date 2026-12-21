namespace Quake;

internal sealed class SkySurface : ResourceLoader<GameMount>
{
	internal const string Asset = "surfaces/sky.surface";
	internal const string MountedPath = "mount://quake/" + Asset;
	protected override object Load() => new Surface { BaseSurface = "surfaces/default.surface", Tags = "sky" };
}
