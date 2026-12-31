using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Wolf3D;

public abstract partial class WolfMount : BaseGameMount
{
	internal abstract Edition Game { get; }
	BaseFileSystem files;
	RetailFiles layout;
	internal MapArchive Maps { get; private set; }
	internal VSwap Pictures { get; private set; }
	internal WolfGraphics GraphicsArchive { get; private set; }
	internal AdLib Audio { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		files = null;
		layout = null;
		IsInstalled = Select( context.GetFileSystem( SteamAppId.Value ), RetailFiles.For( Game ) )
			|| (Game == Edition.Spear && Select( context.GetFileSystem( 2270 ), RetailFiles.BundledSpear ));
	}

	bool Select( BaseFileSystem source, RetailFiles candidate )
	{
		if ( source is null || !candidate.Complete( path => source.FileExists( path ) ) ) return false;
		files = source;
		layout = candidate;
		return true;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		try
		{
			if ( files is null || !layout.Complete( path => files.FileExists( path ) ) )
				throw new InvalidDataException( "Incomplete retail installation" );

			var colors = files.FileExists( layout.GamePal ) ? Read( layout.GamePal ) : null;
			var pictures = new VSwap( Read( layout.Swap ), Palette.Load( Game, colors ) );
			Maps = new MapArchive( Read( layout.MapHead ), Read( layout.MapData ) );
			Pictures = pictures;
			for ( int page = 0; page < pictures.SoundStart; page++ )
			{
				if ( pictures.Page( page ).IsEmpty ) continue;
				string path = page < pictures.SpriteStart ? $"walls/{page:D3}" : $"sprites/{page - pictures.SpriteStart:D3}";
				context.Add( ResourceType.Texture, path, new PictureLoader( page ) );
			}
			if ( Maps.Slots.Any( ClassicMap.Supported ) )
			{
				string root = layout.Folder;
				bool spear = Game == Edition.Spear;
				byte[] Shared( string name ) => Read( root + name + "." + layout.Shared );
				Audio = new AdLib( Shared( "AUDIOHED" ), Shared( "AUDIOT" ), spear );
				GraphicsArchive = new WolfGraphics( Shared( "VGADICT" ), Shared( "VGAHEAD" ), Shared( "VGAGRAPH" ), spear );
				ClassicScene.Register( context, pictures.SpriteStart, pictures.SoundCount, Maps, spear, this );
			}
			IsMounted = true;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException )
		{
			Shutdown();
			context.AddError( $"{Title}: {e.Message}" );
		}
		return Task.CompletedTask;
	}

	byte[] Read( string path )
	{
		using var source = files.OpenRead( path );
		var bytes = new byte[checked((int)source.Length)];
		source.ReadExactly( bytes );
		return bytes;
	}

	protected override void Shutdown()
	{
#if !OFFLINE
		HideCatalogue();
#endif
		Maps = null;
		GraphicsArchive = null;
		Audio = null;
		Pictures?.Dispose();
		Pictures = null;
	}

	sealed class PictureLoader( int page ) : ResourceLoader<WolfMount>
	{
		protected override object Load()
		{
			var pictures = Host?.Pictures;
			if ( IsShutdown || pictures is null ) return null;
			// The reloadable pixel callback must not capture the loader or the mount.
			int index = page;
			return Texture.Create( 64, 64 ).WithName( Path )
				.WithPixelSource( pixels => pictures.WriteRgba( index, pixels ) ).Finish();
		}
	}
}
