using System;

namespace Source1.Valve;

/// <summary>Read only the game's own content roots and its declared shared content.</summary>
public abstract class ValveGameMount : SourceGameMount
{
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

public sealed class HalfLife2Deathmatch : ValveGameMount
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

public sealed class Portal : ValveGameMount
{
	public override string Ident => "portal";
	public override string Title => "Portal";
	public override long AppId => 400;
	protected override string ContentDirectory => "portal";
	protected override string[] SharedDirectories => ["hl2"];
}

public sealed class Portal2 : ValveGameMount
{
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
	internal override void ConfigureSequenceEvents( SourceModelSequenceData[] sequences )
	{
		// L4D plays reload sounds on the viewmodel's matching action layer.
		var reloads = sequences.Where( s => s.Activity?.StartsWith( "ACT_VM_RELOAD", StringComparison.Ordinal ) == true ).ToArray();
		foreach ( var sequence in reloads )
		{
			var layerActivity = sequence.Activity + "_LAYER";
			var layer = Array.Find( reloads, s => s.Activity == layerActivity );
			if ( layer?.Events is not { Length: > 0 } events || !events.Any( Sounds.IsSoundEvent ) ) continue;
			sequence.Events = (sequence.Events ?? []).Where( e => !Sounds.IsSoundEvent( e ) )
				.Concat( events.Where( Sounds.IsSoundEvent ) ).OrderBy( e => e.Cycle ).ToArray();
		}
	}

	protected internal override bool UseDrawSequenceDuration => true;
	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) => new L4d.WeaponData( script )
	{
		SeparateHandsModel = root.GetBlock( "CharacterViewmodelAddon" )?.Values.GetValueOrDefault( "NamVet" )
	};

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

public sealed class Left4Dead2 : ValveGameMount
{
	internal override BspFormat CreateMapFormat() => new LaterMapFormat( versionFirst: true );
	public override string Ident => "l4d2";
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

public sealed class GlobalOffensive : ValveGameMount
{
	internal override BspFormat CreateMapFormat() => new CsgoMapFormat();
	internal override bool HasVtxTopology => true;
	public override string Ident => "csgo";
	public override string Title => "Counter-Strike: Global Offensive";
	public override long AppId => 4465480;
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
