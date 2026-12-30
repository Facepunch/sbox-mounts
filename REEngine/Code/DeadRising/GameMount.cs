using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace REEngine.DeadRising;

public sealed class GameMount : BaseGameMount
{
	public override string Title => "Dead Rising Deluxe Remaster";
	public override string Ident => "drdr";
	public override long? SteamAppId => 2527390;

	internal BaseFileSystem Files { get; private set; }
	internal static GameMount Current { get; private set; }
	PakArchive archive;
	Texture normal;
	internal Texture FlatNormal => normal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 220, 255 } ).Finish();

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( "re_chunk_000.pak" ) == true;
	}

	internal Stream Open( string path ) => Files.OpenRead( path );

	internal MapModelLoader Details( string id )
	{
		var source = new MapSource( archive, Open );
		string prefix = $"{Ident}_{id}";
		return new MapModelLoader( source, new MapMaterialLoader( this, source, prefix ), prefix, new TerrainOverlap( source ) );
	}

	internal readonly HashSet<string> ItemNames = new( StringComparer.OrdinalIgnoreCase );

	protected override Task Mount( MountContext context )
	{
		ItemNames.Clear();
		var pak = new PakArchive();
		foreach ( var path in Files.FindFile( "", "re_chunk_*.pak", false ).OrderBy( x => x, StringComparer.OrdinalIgnoreCase ) )
		{
			using var file = Open( path );
			pak.Add( path, file );
		}

		var registered = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var item in ItemCatalog.Read( pak, Open ) )
		{
			foreach ( var image in item.Surfaces.Values )
			{
				string path = image.Path;
				if ( !registered.Add( path ) ) continue;

				context.Add( ResourceType.Texture, $"textures/{path}", new TextureLoader( image ) );
				context.Add( ResourceType.Material, $"materials/{path}", new MaterialLoader( path ) );
			}

			ItemNames.Add( item.Name );
			context.Add( ResourceType.Model, $"models/items/{item.Name}", new ModelLoader( item ) );
		}

		archive = pak;
		Current = this;
		foreach ( var (name, asset) in new[] { ("sunrise", "t_sunrise_ibl"), ("afternoon", "t_afternoon_ibl_new") } )
		{
			if ( !pak.Find( $"natives/stm/light/ibl/{asset}.tex.240606151", out var image ) ) continue;
			context.Add( ResourceType.Texture, $"textures/sky/{name}", new SkyTextureLoader( image ) );
			context.Add( ResourceType.Material, $"materials/sky/{name}", new SkyMaterialLoader( name ) );
		}

		bool mounted = registered.Count > 0;
		foreach ( var area in Willamette.Layouts() )
		{
			if ( !pak.Find( "natives/stm/" + area.Root + ".21", out _ ) ) continue;
			context.Add( ResourceType.Scene, $"maps/{area.Name}", new MapLoader( area, pak ) );
			mounted = true;
		}
		IsMounted = mounted;
		return Task.CompletedTask;
	}
}
