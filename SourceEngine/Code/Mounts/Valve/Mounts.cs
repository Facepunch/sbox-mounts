using System;

namespace Source1.Valve;

/// <summary>Read only the game's own content roots and its declared shared content.</summary>
public abstract class ValveGameMount : SourceGameMount
{
	internal override Func<MapEntity, string> MapClassFilter( string className ) =>
		className == "filter_combineball_type" ? static _ => "prop_combine_ball" : null;

	protected virtual long SharedInstall => 0;
	protected virtual string[] SharedDirectories => [];
	protected virtual string[] Updates => [];

	private protected override IEnumerable<ContentSource> FindContent( InitializeContext context )
	{
		var fs = context.GetFileSystem( AppId );
		bool Installed( BaseFileSystem root ) => root?.FileExists( $"{ContentDirectory}/gameinfo.txt" ) == true;
		if ( !Installed( fs ) && SharedInstall != 0 ) fs = context.GetFileSystem( SharedInstall );
		if ( !Installed( fs ) ) return null;

		var roots = Updates.Append( ContentDirectory ).Concat( SharedDirectories ).Where( fs.DirectoryExists );
		return roots.SelectMany( folder => GameFiles( fs, folder ) );
	}

	static IEnumerable<ContentSource> GameFiles( BaseFileSystem fs, string folder )
	{
		foreach ( var name in fs.FindFile( folder, "*_dir.vpk" ).Order( StringComparer.OrdinalIgnoreCase ) )
			yield return new( fs, $"{folder}/{name}", true );
		yield return new( fs, folder, false );
	}
}

public sealed class SourceFilmmaker : ValveGameMount
{
	public override string Ident => "sfm";
	public override string Title => "Source Filmmaker";
	public override long AppId => 1840;
	protected override string ContentDirectory => "game/tf_movies";
	// SFM's shared platform content includes the sync marks referenced by the released film sessions.
	protected override string[] SharedDirectories => ["game/tf", "game/hl2", "game/platform"];
	internal override bool HasMixedVtxLayouts => true;
}

public sealed class HalfLifeSource : ValveGameMount
{
	public override string Ident => "hls";
	public override string Title => "Half-Life: Source";
	public override long AppId => 280;
	protected override string ContentDirectory => "hl1";
	protected override string[] SharedDirectories => ["hl2"];
}

public sealed class HalfLifeDeathmatchSource : ValveGameMount
{
	public override string Ident => "hldms";
	public override string Title => "Half-Life Deathmatch: Source";
	public override long AppId => 360;
	protected override string ContentDirectory => "hl1mp";
	protected override string[] SharedDirectories => ["hl1", "hl2"];
}

public sealed partial class HalfLife2Deathmatch : ValveGameMount
{
	public override string Ident => "hl2dm";
	public override string Title => "Half-Life 2: Deathmatch";
	public override long AppId => 320;
	protected override string ContentDirectory => "hl2mp";
	protected override string[] SharedDirectories => ["hl2_complete", "hl2"];
}

public sealed class EpisodeOne : ValveGameMount
{
	public override string Ident => "ep1";
	public override string Title => "Half-Life 2: Episode One";
	public override long AppId => 380;
	protected override string ContentDirectory => "episodic";
	protected override string[] SharedDirectories => ["hl2"];
	protected override long SharedInstall => 220;
}

public sealed class EpisodeTwo : ValveGameMount
{
	public override string Ident => "ep2";
	public override string Title => "Half-Life 2: Episode Two";
	public override long AppId => 420;
	protected override string ContentDirectory => "ep2";
	protected override string[] SharedDirectories => ["episodic", "hl2"];
	protected override long SharedInstall => 220;
}

public sealed class LostCoast : ValveGameMount
{
	public override string Ident => "lostcoast";
	public override string Title => "Half-Life 2: Lost Coast";
	public override long AppId => 340;
	protected override string ContentDirectory => "lostcoast";
	protected override string[] SharedDirectories => ["hl2"];
	protected override long SharedInstall => 220;
}

public sealed partial class Portal : ValveGameMount
{
	public override string Ident => "portal";
	public override string Title => "Portal";
	public override long AppId => 400;
	protected override string ContentDirectory => "portal";
	protected override string[] SharedDirectories => ["hl2"];
}

public sealed class Portal2 : ValveGameMount
{
	internal override Action<BspFile, GameObject, IReadOnlySet<int>> ConfigureBrush => Portals.PortalSurfaceFlags.Build;
	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		var type = entity.Get( "classname" );
		if ( type is not ("prop_tractor_beam" or "prop_wall_projector") ) return Portal.CreateVolume( entity, world, bsp );
		var field = CreateMapItem<Source1.Portal2.FieldProjector>( entity, world, type == "prop_tractor_beam" ? "excursion_funnel" : "hard_light_bridge" );
		if ( field is null ) return null;
		field.Powered = entity.Integer( "startenabled", 1 ) != 0;
		field.Speed = entity.Number( "linearforce", 250 );
		field.GameObject.Enabled = true;
		return field;
	}

	internal override BspFormat CreateMapFormat() => new LaterMapFormat();
	internal override bool HasVtxTopology => true;
	public override string Ident => "portal2";
	public override string Title => "Portal 2";
	public override long AppId => 620;
	protected override string ContentDirectory => "portal2";
	protected override string[] Updates => ["update", "portal2_dlc2", "portal2_dlc1"];
}

public sealed partial class Left4Dead : ValveGameMount
{
	internal override void ConfigureSequenceEvents( SourceModelSequenceData[] sequences ) => CopyActionEvents( sequences, L4d.WeaponViewModel.LayerActivity );

	internal static void CopyActionEvents( SourceModelSequenceData[] sequences, Func<string, string> layerActivity )
	{
		// Gameplay selects the full activity. L4D puts its sounds, flash and brass on the viewmodel action layer.
		foreach ( var sequence in sequences )
		{
			if ( sequence.Delta || layerActivity( sequence.Activity ) is not { } activity ) continue;
			var layer = Array.Find( sequences, s => s.Activity == activity );
			if ( layer?.Events is not { Length: > 0 } events ) continue;
			bool FromLayer( SourceModelSequenceData.Event e ) => Sounds.IsSoundEvent( e ) || AnimEvents.IsMuzzleFlash( e ) || e.Name == "AE_CL_CREATE_PARTICLE_BRASS";
			var added = events.Where( FromLayer ).DistinctBy( e => (e.Cycle, e.Name, e.Id, e.Options) ).ToArray();
			if ( added.Length == 0 ) continue;
			var hasSound = added.Any( Sounds.IsSoundEvent );
			var hasFlash = added.Any( AnimEvents.IsMuzzleFlash );
			var hasBrass = added.Any( e => e.Name == "AE_CL_CREATE_PARTICLE_BRASS" );
			sequence.Events = (sequence.Events ?? []).Where( e => !(hasSound && Sounds.IsSoundEvent( e ))
					&& !(hasFlash && AnimEvents.IsMuzzleFlash( e )) && !(hasBrass && e.Name == "AE_CL_CREATE_PARTICLE_BRASS" ) )
				.Concat( added.Select( e => ResolveBrassPort( sequence.Activity, e ) ) ).OrderBy( e => e.Cycle ).ToArray();
		}
	}

	// The dual model has separate shell ports even when its event names the single pistol's port.
	static SourceModelSequenceData.Event ResolveBrassPort( string activity, SourceModelSequenceData.Event e )
	{
		if ( e.Name != "AE_CL_CREATE_PARTICLE_BRASS" || !activity.EndsWith( "_DUAL_PISTOL" ) ) return e;
		var particle = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
		var port = activity.StartsWith( "ACT_VM_SECONDARYATTACK_" ) ? "shell_r" : "shell_l";
		return new() { Cycle = e.Cycle, Name = e.Name, Id = e.Id, Options = $"{particle} start_at_attachment {port}" };
	}

	protected internal override bool UseDrawSequenceDuration => true;
	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) => new L4d.WeaponData( script, root.GetBlock( "CharacterViewmodelAddon" )?.Values );

	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) => ammo.ToUpperInvariant() switch
	{
		"AMMO_TYPE_SMG" => ("Submachine Gun Ammo", 480),
		"AMMO_TYPE_ASSAULTRIFLE" => ("Assault Rifle Ammo", 360),
		"AMMO_TYPE_BUCKSHOT" => ("Shotgun Shells", 128),
		"AMMO_TYPE_MOLOTOV" => ("Molotov", 1),
		"AMMO_TYPE_PIPEBOMB" => ("Pipe Bomb", 1),
		"AMMO_TYPE_HUNTINGRIFLE" => ("Hunting Rifle Ammo", 150),
		_ => base.AmmoDefaults( ammo )
	};

	internal override BspFormat CreateMapFormat() => new LaterMapFormat();
	public override string Ident => "l4d";
	public override string Title => "Left 4 Dead";
	public override long AppId => 500;
	protected override string ContentDirectory => "left4dead";
	protected override string[] Updates => ["left4dead_dlc3"];
	protected override string[] SharedDirectories => ["hl2"];
}

public sealed partial class Left4Dead2 : ValveGameMount
{
	internal override string MapEntityPatchPath( string map ) => $"{Path.ChangeExtension( map, null )}_l_0.lmp";
	internal override BspFormat CreateMapFormat() => new LaterMapFormat( versionFirst: true );
	public override string Ident => "l4d2";
	internal override float ViewModelFov => 51;
	public override string Title => "Left 4 Dead 2";
	public override long AppId => 550;
	protected override string ContentDirectory => "left4dead2";
	protected override string[] SharedDirectories => ["hl2"];
	protected override string[] Updates => ["update", "left4dead2_dlc3", "left4dead2_dlc2", "left4dead2_dlc1"];
}

public sealed class AlienSwarm : ValveGameMount
{
	internal override BspFormat CreateMapFormat() => new LaterMapFormat();
	internal override bool HasVtxTopology => true;
	public override string Ident => "alienswarm";
	public override string Title => "Alien Swarm";
	public override long AppId => 630;
	protected override string ContentDirectory => "swarm";
	protected override string[] SharedDirectories => ["swarm_base", "platform"];
}

public sealed partial class GlobalOffensive : ValveGameMount
{
	internal override BspFormat CreateMapFormat() => new CsgoMapFormat();
	internal override string ResolveShader( string shader ) => shader == "character" ? "vertexlitgeneric" : base.ResolveShader( shader );
	internal override bool HasVtxTopology => true;
	public override string Ident => "csgo";
	public override string Title => "Counter-Strike: Global Offensive";
	public override long AppId => 4465480;
	public override string CapsuleUrl => "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/4465480/a7ec167096e887d775d775fbb8b7b5efc4186291/header.jpg";
	protected override string ContentDirectory => "csgo";
	protected override long SharedInstall => 730;
}

public sealed class Dota : ValveGameMount
{
	internal override BspFormat CreateMapFormat() => new DotaMapFormat();
	internal override bool HasVtxTopology => true;
	public override string Ident => "dota";
	public override string Title => "Dota 2 (Source 1)";
	public override long AppId => 570;
	protected override string ContentDirectory => "dota";
}
