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

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( "re_chunk_000.pak" ) == true;
	}

	internal Stream Open( string path ) => Files.OpenRead( path );

	protected override Task Mount( MountContext context )
	{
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

			context.Add( ResourceType.Model, $"models/items/{item.Name}", new ModelLoader( item ) );
		}

		IsMounted = registered.Count > 0;
		return Task.CompletedTask;
	}
}
