using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

namespace UnrealEngine2.ChaosTheory;

public sealed class GameMount : BaseGameMount
{
	public override string Title => "Tom Clancy's Splinter Cell Chaos Theory";
	public override string Ident => "scct";
	public override long? SteamAppId => 13570;

	internal BaseFileSystem Files { get; private set; }
	internal ResourceCatalog Catalog { get; private set; }
	Texture flatNormal;
	internal Texture FlatNormal => flatNormal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 225, 255 } ).Finish();

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( UmdArchive.Filename ) == true;
	}

	internal Stream Open() => Files.OpenRead( UmdArchive.Filename );

	protected override Task Mount( MountContext context )
	{
		using var stream = Open();
		Catalog = new ResourceCatalog( stream );
		var props = Catalog.Props.ToList();
		var materials = props.SelectMany( m => m.Sections ).Select( s => s.Surface ).ToHashSet();
		var images = materials.Select( m => Catalog.Surfaces[m].Texture.Name ).ToHashSet();
		var registered = new HashSet<string>();

		foreach ( var (name, surface) in Catalog.Surfaces )
		{
			if ( surface.Texture is { } image && registered.Add( image.Name ) )
			{
				var texture = new TextureLoader( image );
				if ( !images.Contains( image.Name ) ) texture.Flags = ResourceFlags.DeveloperOnly;
				context.Add( ResourceType.Texture, $"textures/{image.Name}", texture );
			}

			var material = new MaterialLoader( surface );
			if ( !materials.Contains( name ) ) material.Flags = ResourceFlags.DeveloperOnly;
			context.Add( ResourceType.Material, $"materials/{name}", material );
		}

		foreach ( var item in props )
		{
			context.Add( ResourceType.Model, $"models/{item.Name}", new ModelLoader( item ) );
		}

		foreach ( var file in Files.FindFile( "Data/Maps", "*.scl" ) )
		{
			string name = System.IO.Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
			if ( name.Length < 4 || !char.IsAsciiDigit( name[0] ) || !char.IsAsciiDigit( name[1] ) || name[2] != '_' ) continue;
			if ( name != ResourceCatalog.Normalize( name ) ) continue;
			context.Add( ResourceType.Scene, $"maps/{name}", new MapLoader( file, name ) );
		}

		IsMounted = props.Count > 0;
		return Task.CompletedTask;
	}
}
