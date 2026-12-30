using Sandbox;
using Sandbox.Mounting;
using System;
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
	VersusCatalog versus;
	internal VersusCatalog Versus => versus ??= new VersusCatalog( Libraries(), path => Files.OpenRead( path ) );

	IEnumerable<string> Libraries()
	{
		const string meshes = VersusCatalog.Folder + "/StaticMeshes";
		const string textures = VersusCatalog.Folder + "/Textures";
		foreach ( string file in Files.FindFile( meshes, "*.usx" ) ) yield return $"{meshes}/{file}";
		foreach ( string file in Files.FindFile( textures, "*.utx" ) ) yield return $"{textures}/{file}";
	}

	Texture flatNormal;
	internal Texture FlatNormal => flatNormal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 225, 255 } ).Finish();

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( UmdArchive.Filename ) == true;
	}

	internal Stream Open() => Files.OpenRead( UmdArchive.Filename );

	void RegisterEffects( MountContext context )
	{
		foreach ( string bank in new[] { "Armes_impacts", "Sound_Persos", "Interface" } )
		{
			string file = $"{VersusCatalog.Folder}/Sounds/{bank}.uax";
			if ( !Files.FileExists( file ) ) continue;
			try
			{
				using var stream = Files.OpenRead( file );
				foreach ( var effect in VersusSound.Index( file, stream ) )
				{
					context.Add( ResourceType.Sound, $"sounds/versus/{effect.Name}", new VersusSoundLoader( effect ) );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or EndOfStreamException )
			{
				Log.Warning( $"Could not read effects from {file}: {e.Message}" );
			}
		}
	}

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

		const string lighting = "04_GCS_EdLights.unr";
		if ( Files.FileExists( $"Data/Maps/{lighting}" ) )
			context.Add( ResourceType.Scene, "maps/ed_04_gcs_edlights", new MapLoader( lighting, "ed_04_gcs_edlights" ) );

		if ( Files.DirectoryExists( VersusCatalog.Folder + "/StaticMeshes" ) && Files.DirectoryExists( VersusCatalog.Folder + "/Textures" ) )
		{
			AddVersus( context, "Maps", "vs_" );
			AddVersus( context, "MapsEd", "vs_ed_" );
		}

		void AddVersus( MountContext target, string folder, string prefix )
		{
			string path = $"{VersusCatalog.Folder}/{folder}";
			if ( !Files.DirectoryExists( path ) ) return;
			foreach ( string file in Files.FindFile( path, "*.sdc" ) )
			{
				string level = System.IO.Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
				if ( level is "entry" or "lobby" || level != ResourceCatalog.Normalize( level ) ) continue;
				string name = prefix + level;
				target.Add( ResourceType.Scene, $"maps/{name}", new MapLoader( $"{path}/{file}", name ) );
			}
		}

		RegisterEffects( context );
		IsMounted = props.Count > 0;
		return Task.CompletedTask;
	}
}
