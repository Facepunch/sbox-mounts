using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;
using System.Threading.Tasks;

namespace BlakeStone;

public sealed class BlakeStoneMount : BaseGameMount
{
	public override string Ident => "bstone";
	public override string Title => "Blake Stone: Aliens of Gold";
	public override long? SteamAppId => 358190;

	const string Folder = "Blake Stone - Aliens of Gold/";
	static readonly string[] Required = ["MAPHEAD", "MAPTEMP", "VSWAP", "VGAHEAD", "VGADICT", "VGAGRAPH", "AUDIOHED", "AUDIOT"];
	BaseFileSystem files;
	internal AdLib Audio { get; private set; }
	internal HintBank Hints { get; private set; }
	internal StatusArt Status { get; private set; }
	internal InfoFont Font { get; private set; }
	internal MapArchive Maps { get; private set; }
	internal VSwap Pictures { get; private set; }

	static string FileName( string name ) => $"{Folder}{name}.BS6";

	bool Complete()
	{
		if ( files is null ) return false;
		foreach ( var name in Required )
			if ( !files.FileExists( FileName( name ) ) ) return false;
		return true;
	}

	protected override void Initialize( InitializeContext context )
	{
		files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Complete();
		if ( !IsInstalled ) files = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		try
		{
			if ( !Complete() )
				throw new InvalidDataException( "Incomplete retail installation" );

			Maps = new MapArchive( Read( "MAPHEAD" ), Read( "MAPTEMP" ) );
			var pictures = Pictures = new VSwap( Read( "VSWAP" ), Palette.Load() );
			Audio = new AdLib( Read( "AUDIOHED" ), Read( "AUDIOT" ) );
			var nodes = Read( "VGADICT" );
			var offsets = Read( "VGAHEAD" );
			var graph = Read( "VGAGRAPH" );
			Font = new InfoFont( nodes, offsets, graph );
			Hints = new HintBank( nodes, offsets, graph );
			Status = new StatusArt( nodes, offsets, graph );
			for ( int page = 0; page < pictures.SoundStart; page++ )
			{
				if ( pictures.Page( page ).IsEmpty ) continue;
				string path = page < pictures.SpriteStart ? $"walls/{page:D3}" : $"sprites/{page - pictures.SpriteStart:D3}";
				context.Add( ResourceType.Texture, path, new PictureLoader( page ) );
			}
#if !OFFLINE
			BlakeScene.Register( context, pictures.SpriteStart, Maps );
#endif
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
		using var source = files.OpenRead( FileName( path ) );
		var bytes = new byte[checked((int)source.Length)];
		source.ReadExactly( bytes );
		return bytes;
	}

	protected override void Shutdown()
	{
		Audio = null;
		Hints = null;
		Status = null;
		Font = null;
		Maps = null;
		Pictures?.Dispose();
		Pictures = null;
	}

	sealed class PictureLoader( int page ) : ResourceLoader<BlakeStoneMount>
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
