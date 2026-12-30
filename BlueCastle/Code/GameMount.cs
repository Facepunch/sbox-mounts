using Sandbox;
using Sandbox.Mounting;
using System.IO;
using System.Threading.Tasks;

namespace BlueCastle;

public sealed class DeadRising2Mount : GameMount
{
	public override string Title => "Dead Rising 2";
	public override string Ident => "dr2";
	public override long? SteamAppId => 45740;
}

public sealed class DeadRising3Mount : GameMount
{
	public override string Title => "Dead Rising 3";
	public override string Ident => "dr3";
	public override long? SteamAppId => 265550;
	internal static DeadRising3Mount Current { get; set; }
}

public abstract class GameMount : BaseGameMount
{
	Texture normal;
	internal Texture FlatNormal => normal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 220, 255 } ).Finish();
	internal BaseFileSystem Files { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( BigArchive.Filename ) == true;
	}

	internal Stream Open() => Files.OpenRead( BigArchive.Filename );
	internal Stream OpenMapFile( string name ) => Files.FileExists( name ) ? Files.OpenRead( name ) : null;

	protected override Task Mount( MountContext context )
	{
		using var stream = Open();
		bool mounted = false;
		foreach ( var item in ItemCatalog.Read( stream, this is DeadRising3Mount ) )
		{
			// Texture names are local to the package, even for items sharing an atlas.
			foreach ( var pair in item.Surfaces )
			{
				string path = $"items/{item.Name}/{pair.Key}";
				context.Add( ResourceType.Texture, $"textures/{path}", new TextureLoader( pair.Key, pair.Value ) );
				context.Add( ResourceType.Material, $"materials/{path}", new MaterialLoader( path ) );
			}
			context.Add( ResourceType.Model, $"models/items/{item.Name}", new ModelLoader( item ) );
			mounted = true;
		}

		if ( this is DeadRising2Mount && Files.FileExists( FortuneCity.Definitions ) )
		{
			foreach ( var area in FortuneCity.Layouts( OpenMapFile ) )
			{
				if ( area.Zones.Length == 0 ) continue;
				context.Add( ResourceType.Scene, $"maps/{area.Name}", new MapLoader( area ) );
				mounted = true;
			}
		}

		if ( this is DeadRising3Mount city && Files.FileExists( CityLayout.Catalogue ) )
		{
			DeadRising3Mount.Current = city;
			context.Add( ResourceType.Scene, "maps/los_perdidos", new MapLoader() );
			mounted = true;
		}
		IsMounted = mounted;
		return Task.CompletedTask;
	}
}
