using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
	internal Dictionary<string, List<string>> Levels { get; private set; }
	internal List<string> Additional { get; } = new();

	internal void Register( MountContext context )
	{
		Current = this;
		using ( var sky = OpenMapFile( SkyLoader.CityImages ) )
		{
			if ( sky is not null )
			{
				var images = BigArchive.Open( sky );
				foreach ( var name in new[] { "day", "evening", "morning", "sunset" } )
				{
					if ( !images.TryGetValue( name + "_sky", out var image ) ) continue;
					context.Add( ResourceType.Texture, $"textures/sky/{name}", new SkyTextureLoader( image ) );
					context.Add( ResourceType.Material, $"materials/sky/{name}", new SkyMaterialLoader( name ) );
				}
			}
		}

		Levels = CitySetting.Index( Files.FindFile( "data/levels", "*.bin", false ) );
		Additional.Clear();
		foreach ( var folder in new[] { "data/dynamicprops/dlc", "data/dynamicprops_dr3/dlc" } )
		{
			if ( !Files.DirectoryExists( folder ) ) continue;
			foreach ( var name in Files.FindFile( folder, "*.big", false ) )
				Additional.Add( folder + "/" + Path.GetFileName( name ) );
		}

		foreach ( var layout in CitySetting.Layouts )
		{
			if ( layout.Episode > 0 && (!Files.FileExists( $"dlc/dlc_episode{layout.Episode}.bin" ) ||
				!Files.FileExists( $"dlc/dlc_episode{layout.Episode}_scriptmission.bin" ) || Additional.Count == 0) ) continue;
			if ( !layout.Select( Levels ).Any() ) continue;
			context.Add( ResourceType.Scene, $"maps/{layout.Name}", new MapLoader( city: layout ) );
		}
	}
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

	void RegisterEffects( MountContext context, Stream assets )
	{
		// Multiple banks include identical copies of common impact sounds.
		var names = new HashSet<string>();
		void Add( MountContext context, EffectBank bank, Stream stream )
		{
			try
			{
				foreach ( var sample in bank.Index( stream ) )
				{
					if ( !names.Add( sample.Name ) ) continue;
					context.Add( ResourceType.Sound, $"sounds/foley/{sample.Name}", new EffectLoader( sample ) );
				}
			}
			catch ( Exception e ) when ( e is InvalidDataException or EndOfStreamException )
			{
				Log.Warning( $"Could not read effects from {bank.File} at {bank.Archive?.Offset ?? 0}: {e.Message}" );
			}
		}

		if ( this is DeadRising2Mount )
		{
			assets.Position = 0;
			foreach ( var (name, entry) in BigArchive.Open( assets ) )
				if ( EffectBank.Selected( name ) ) Add( context, new EffectBank( BigArchive.Filename, entry ), assets );
		}
		else if ( Files.DirectoryExists( "data/audio" ) )
		{
			foreach ( string name in Files.FindFile( "data/audio", "fx_*.big", false ) )
			{
				if ( !EffectBank.Selected( name ) ) continue;
				string path = $"data/audio/{Path.GetFileName( name )}";
				using var stream = Files.OpenRead( path );
				Add( context, new EffectBank( path, null ), stream );
			}
		}
	}

	internal readonly HashSet<string> ItemNames = new( StringComparer.OrdinalIgnoreCase );

	protected override Task Mount( MountContext context )
	{
		ItemNames.Clear();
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
			ItemNames.Add( item.Name );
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
			city.Register( context );
			mounted = true;
		}

		RegisterEffects( context, stream );
		IsMounted = mounted;
		return Task.CompletedTask;
	}
}
