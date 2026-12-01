using System;
using GoldSrc.HalfLife;

namespace GoldSrc;

/// <summary>
/// A mounting implementation for Half-Life 1
/// </summary>
public abstract partial class GameMount : BaseGameMount
{
	public abstract long AppId { get; }

	public override long? SteamAppId => AppId;

	public abstract IReadOnlyList<string> GameDirs { get; }
	internal virtual Maps.UseType ConfigureRelay( Maps.Relay relay, Bsp.Entity entity ) => entity.GetInt( "triggerstate" ) switch
	{
		0 => Maps.UseType.Off,
		2 => Maps.UseType.Toggle,
		_ => Maps.UseType.On
	};

	internal virtual Maps.MapEntity CreatePointEntity( Bsp.Entity entity ) => null;
	internal virtual void ConfigurePush( Maps.PushTrigger trigger ) { }
	internal virtual bool IsPlayerStart( string name ) => false;

	internal BaseFileSystem FileSystem { get; private set; }
	NpcAudio _npcAudio;
	internal NpcAudio NpcAudio => IsMounted ? _npcAudio ??= new( this ) : HalfLife.NpcAudio.Empty;

	protected override void Shutdown()
	{
		_indexedSpriteFrames.Clear();
		_trailMaterials.Clear();
		_indexedSprites.Clear();
		_npcAudio = null;
		base.Shutdown();
	}

	internal virtual string ReadText( string path ) => FileSystem.ReadAllText( path );
	internal virtual bool HasContent( string path ) => FileSystem.FileExists( path );
	internal virtual byte[] ReadContent( string path ) => FileSystem.ReadAllBytes( path ).ToArray();

	private readonly Dictionary<string, Wad> wads = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Every WAD3 found in the mounted game directories, keyed by file name without extension.
	/// Maps reference these by name in their worldspawn "wad" key.
	/// </summary>
	public IReadOnlyDictionary<string, Wad> Wads => wads;

	/// <summary>
	/// Resolve a game relative path (like "gfx/env/desertup.tga") against the mounted game
	/// directories, in priority order, so HD content wins over the base game.
	/// </summary>
	public string FindFile( string relativePath )
	{
		if ( FileSystem is null || GameDirs is null )
			return null;

		foreach ( var dir in GameDirs )
		{
			var fullPath = Path.Combine( dir, relativePath ).Replace( '\\', '/' );
			if ( HasContent( fullPath ) )
				return fullPath;
		}

		return FindFallbackFile( relativePath );
	}

	protected virtual string FindFallbackFile( string relativePath ) => null;
	protected virtual IReadOnlyList<string> SharedNpcModels => [];

	/// <summary>
	/// Resolve the game-relative path for building "mount://" resource paths.
	/// </summary>
	public string FindMountPath( string relativePath ) => FindFile( relativePath );

	protected override void Initialize( InitializeContext context )
	{
		FileSystem = context.GetFileSystem( AppId );
		IsInstalled = FileSystem is not null;
	}

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null || GameDirs is null || GameDirs.Count == 0 )
			return Task.CompletedTask;

		wads.Clear();
		_sprites.Clear();
		var registry = this is HalfLifeMount or CryOfFearMount ? new NpcRegistry( Ident ) : null;
		var weapons = Game.TypeLibrary.GetTypes<StudioWeapon>()
			.Select( type => (Type: type, Pickup: type.GetAttribute<WeaponPickupAttribute>()) )
			.Where( entry => entry.Pickup?.Mount == Ident ).ToArray();
		var viewModels = weapons.SelectMany( entry => entry.Pickup.ViewModelPaths ).ToHashSet( System.StringComparer.OrdinalIgnoreCase );
		var gameplayModels = registry is not null || weapons.Length > 0 ? new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ) : null;
		var originalModels = new Dictionary<string, string>( System.StringComparer.OrdinalIgnoreCase );
		foreach ( var dir in GameDirs )
		{
			if ( !FileSystem.DirectoryExists( dir ) )
				continue;

			foreach ( var relativePath in FileSystem.FindFile( dir, "*.*", true ) )
			{
				var fullPath = Path.Combine( dir, relativePath );
				var ext = Path.GetExtension( fullPath )?.ToLowerInvariant();
				if ( string.IsNullOrEmpty( ext ) )
					continue;

				var path = fullPath.Replace( '\\', '/' );

				if ( ext == ".wad" )
				{
					try
					{
						var wad = new Wad();
						wad.LoadWadFile( FileSystem, fullPath );
						var wadName = Path.GetFileNameWithoutExtension( path );

						wads.TryAdd( wadName, wad );

						foreach ( var lump in wad.Lumps )
						{
							if ( lump.Type != 67 ) continue;

							var texture = new WadTextureLoader( wad, lump.Name, wadName.Equals( "decals", System.StringComparison.OrdinalIgnoreCase ) );
							context.Add( ResourceType.Texture, $"{dir}/textures/{wadName}/{lump.Name}", texture );
							context.Add( ResourceType.Material, $"{dir}/materials/{wadName}/{lump.Name}", new MaterialLoader( texture.Path, lump.Name ) );
						}
					}
					catch ( System.Exception ex )
					{
						Log.Trace( $"Failed to load WAD {fullPath}: {ex.Message}" );
					}

					continue;
				}

				if ( ext == ".mdl" )
				{
					using var stream = FileSystem.OpenRead( fullPath );
					using var reader = new BinaryReader( stream );

					if ( reader.BaseStream.Length < 244 || reader.ReadInt32() != 0x54534449 || reader.ReadInt32() != 10 )
						continue;

					stream.Seek( 204, SeekOrigin.Begin );
					if ( reader.ReadInt32() <= 0 )
						continue;

					var modelPath = relativePath.Replace( '\\', '/' );
					var npc = registry?.FindModel( modelPath );
					var animated = npc is not null || viewModels.Contains( modelPath );
					context.Add( ResourceType.Model, path, new ModelLoader( fullPath, animated, npc ) );
					gameplayModels?.TryAdd( modelPath, path );
					if ( this is HalfLifeMount && dir == "valve" ) originalModels[modelPath] = path;
				}
				else if ( ext == ".wav" )
				{
					var loop = this is CryOfFearMount && relativePath.Replace( '\\', '/' )
						.ToLowerInvariant() is ("sound/weapons/tmp/tmp_shoot_loop.wav" or "sound/weapons/mp5/mp5_shoot_loop.wav");
					context.Add( ResourceType.Sound, path, new WavSoundLoader( fullPath, loop ) );
				}
				else if ( ext == ".mp3" && relativePath.Replace( '\\', '/' ).StartsWith( "media/", StringComparison.OrdinalIgnoreCase ) )
				{
					context.Add( ResourceType.Sound, path, new MusicLoader( fullPath ) );
				}
				else if ( ext == ".spr" )
				{
					MountSprite( context, path );
				}
				else if ( ext == ".bsp" )
				{
					context.Add( ResourceType.Scene, path, new Maps.MapLoader( fullPath ) );
				}
			}
		}

		MountSurfaces( context );
		MountDecals( context );
		if ( registry?.HasEntries == true )
		{
			foreach ( var relativePath in SharedNpcModels )
			{
				if ( gameplayModels.ContainsKey( relativePath ) || registry.FindModel( relativePath ) is not { } npc ||
					FindFallbackFile( relativePath ) is not { } path ) continue;

				context.Add( ResourceType.Model, path, new ModelLoader( path, true, npc ) );
				gameplayModels.Add( relativePath, path );
			}
			registry.Mount( context, gameplayModels, originalModels );
		}
		if ( this is HalfLifeMount )
			context.Add( ResourceType.GameResource, Rifle.GrenadeAmmoPath, new AmmoLoader( "AR grenades", 10 ) );
		if ( weapons.Length > 0 )
			MountWeapons( context, gameplayModels, weapons );
		if ( this is HalfLifeMount )
		{
			MountHalfLifeAmmoPickups( context, gameplayModels );
			MountHalfLifeSuitItems( context, gameplayModels );
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	private static void MountHalfLifeSuitItems( MountContext context, Dictionary<string, string> models )
	{
		(string ClassName, string Title, string Model)[] pickups =
		[
			("item_healthkit", "Health Kit", "w_medkit"),
			("item_battery", "HEV Battery", "w_battery"),
			("item_suit", "HEV Suit", "w_suit"),
			("item_longjump", "Long Jump Module", "w_longjump"),
		];
		foreach ( var (className, title, model) in pickups )
		{
			if ( !models.TryGetValue( $"models/{model}.mdl", out var modelPath ) ) continue;
			var loader = new SuitItemLoader( className, title, modelPath );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{className}.prefab", loader );
		}
	}

	private static void MountHalfLifeAmmoPickups( MountContext context, Dictionary<string, string> models )
	{
		(string ClassName, string Title, string Model, string Pool, int Amount)[] pickups =
		[
			("ammo_9mmclip", "9mm Pistol Magazine", "w_9mmclip", "9mm", 17),
			("ammo_9mmar", "MP5 Magazine", "w_9mmarclip", "9mm", 50),
			("ammo_9mmbox", "9mm Ammo Box", "w_chainammo", "9mm", 200),
			("ammo_argrenades", "MP5 Grenades", "w_argrenade", "argrenades", 2),
			("ammo_buckshot", "Shotgun Shells", "w_shotbox", "buckshot", 12),
			("ammo_357", ".357 Rounds", "w_357ammobox", "357", 6),
			("ammo_gaussclip", "Uranium", "w_gaussammo", "uranium", 20),
			("ammo_crossbow", "Crossbow Bolts", "w_crossbow_clip", "bolts", 5),
			("ammo_rpgclip", "RPG Rocket", "w_rpgammo", "rockets", 1),
		];
		foreach ( var (className, title, model, pool, amount) in pickups )
		{
			if ( !models.TryGetValue( $"models/{model}.mdl", out var modelPath ) ) continue;
			var loader = new AmmoPickupLoader( title, modelPath, pool, amount );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{className}.prefab", loader );
		}
	}
}

public partial class HalfLifeMount : GameMount
{

	public override string Ident => "hl1";
	public override string Title => "Half-Life";
	public override long AppId => 70;
	public override IReadOnlyList<string> GameDirs => ["valve_hd", "valve"];


}

public class OpposingForceMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name == "info_ctfspawn";
	public override string Ident => "opfor";
	public override string Title => "Half-Life: Opposing Force";
	public override long AppId => 50;
	public override IReadOnlyList<string> GameDirs => ["gearbox_hd", "gearbox"];
}

public class BlueShiftMount : GameMount
{
	public override string Ident => "bshift";
	public override string Title => "Half-Life: Blue Shift";
	public override long AppId => 130;
	public override IReadOnlyList<string> GameDirs => ["bshift_hd", "bshift"];
}

public class CounterStrikeMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name == "info_vip_start";
	public override string Ident => "cstrike";
	public override string Title => "Counter-Strike";
	public override long AppId => 10;
	public override IReadOnlyList<string> GameDirs => ["cstrike_hd", "cstrike"];
}

public class ConditionZeroMount : CounterStrikeMount
{
	public override string Ident => "czero";
	public override string Title => "Counter-Strike: Condition Zero";
	public override long AppId => 80;
	public override IReadOnlyList<string> GameDirs => ["czero_hd", "czero"];
}

public class RicochetMount : GameMount
{
	internal override void ConfigurePush( Maps.PushTrigger trigger ) => trigger.ScaleByTickRate = true;
	public override string Ident => "ricochet";
	public override string Title => "Ricochet";
	public override long AppId => 60;
	public override IReadOnlyList<string> GameDirs => ["ricochet_hd", "ricochet"];
}

public class TeamFortressClassicMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name is "info_player_teamspawn" or "i_p_t";
	public override string Ident => "tfc";
	public override string Title => "Team Fortress Classic";
	public override long AppId => 20;
	public override IReadOnlyList<string> GameDirs => ["tfc_hd", "tfc"];
}

public class DeathmatchClassicMount : GameMount
{
	internal override void ConfigurePush( Maps.PushTrigger trigger )
	{
		trigger.PlayersOnly = true;
		trigger.ScaleByTickRate = true;
	}

	public override string Ident => "dmc";
	public override string Title => "Deathmatch Classic";
	public override long AppId => 40;
	public override IReadOnlyList<string> GameDirs => ["dmc_hd", "dmc"];
}

public class DayOfDefeatMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name is "info_player_allies" or "info_player_axis" or "info_initial_player_allies" or "info_initial_player_axis";
	public override string Ident => "dod";
	public override string Title => "Day of Defeat";
	public override long AppId => 30;
	public override IReadOnlyList<string> GameDirs => ["dod_hd", "dod"];
}

public partial class CryOfFearMount : GameMount
{
	internal override bool IsPlayerStart( string name ) => name is "cof_coop_spawn1" or "cof_coop_spawn2" or "cof_coop_spawn3" or "cof_coop_spawn4";
	public override string Ident => "cof";
	public override string Title => "Cry of Fear";
	public override long AppId => 223710;
	public override IReadOnlyList<string> GameDirs => ["cryoffear"];

	string _textLanguage;
	string[] _phoneMessages = [];
	string[] _subtitles = [];

	internal string GetPhoneMessage( int screen )
	{
		LoadLocalizedText();
		return LineAt( _phoneMessages, screen )?.Trim( '"' );
	}

	internal string GetSubtitle( int number )
	{
		LoadLocalizedText();
		return LineAt( _subtitles, number - 1 )?.TrimEnd( '*' );
	}

	static string LineAt( string[] lines, int index ) =>
		index >= 0 && index < lines.Length ? lines[index].Trim() : null;

	void LoadLocalizedText()
	{
		var language = Game.Language.SelectedCode;
		if ( _textLanguage == language ) return;

		var folder = language switch
		{
			"nl" => "dutch",
			"fr" => "french",
			"de" => "german",
			"nb" or "nn" or "no" => "norwegian",
			"es" => "spanish",
			"sv" => "swedish",
			_ => null
		};
		_phoneMessages = ReadLocalizedLines( folder, "phone_messages.txt" );
		_subtitles = ReadLocalizedLines( folder, "subtitles.txt" );
		_textLanguage = language;
	}

	string[] ReadLocalizedLines( string folder, string file )
	{
		var path = (folder is null ? null : FindFile( $"txtfiles/languages/{folder}/{file}" ))
			?? FindFile( $"txtfiles/{file}" );
		if ( path is null ) return [];

		var source = FileSystem.ReadAllText( path );
		if ( source.Contains( '\uFFFD' ) )
			source = System.Text.Encoding.Latin1.GetString( FileSystem.ReadAllBytes( path ) );
		return source.Split( '\n' );
	}

	protected override Task Mount( MountContext context )
	{
		CryOfFear.PortableLight.MountCookies( this, context );
		CryOfFear.CampaignArt.Mount( this, context, "gfx/vgui/boss" );
		CryOfFear.CampaignArt.Mount( this, context, "gfx/vgui/items", recursive: true );
		return base.Mount( context );
	}
}
