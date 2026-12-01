using GoldSrc.Bsp;
using Sandbox.Mounting;

namespace GoldSrc.CryOfFear;

internal static class CampaignArt
{
	internal static string TexturePath( CryOfFearMount mount, string path ) =>
		!string.IsNullOrWhiteSpace( path ) && mount.FindFile( path ) is { } file ? $"mount://{mount.Ident}/{file.Replace( '\\', '/' )}.vtex" : null;

	internal static void Mount( CryOfFearMount mount, MountContext context, string directory, bool recursive = false )
	{
		foreach ( var root in mount.GameDirs )
		{
			var path = $"{root}/{directory}";
			if ( mount.FileSystem?.DirectoryExists( path ) != true ) continue;
			foreach ( var name in mount.FileSystem.FindFile( path, "*.tga", recursive ) )
			{
				var file = $"{path}/{name}".Replace( '\\', '/' );
				context.Add( ResourceType.Texture, file, new ArtLoader( file ) );
			}
		}
	}

	sealed class ArtLoader( string path ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( SkyImage.Load( Host.FileSystem, path ) is not { } image ) return null;
			return Texture.Create( image.Width, image.Height, ImageFormat.RGBA8888 )
				.WithName( Path ).WithData( image.Rgba ).WithStaticUsage().Finish();
		}
	}
}
