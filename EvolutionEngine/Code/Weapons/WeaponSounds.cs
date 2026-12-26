using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>One of the sounds that a gun makes at the same time when it fires.</summary>
/// <param name="ForOwner">Whether the player who fires hears it.</param>
/// <param name="ForOthers">Whether everyone else does.</param>
/// <param name="Clip">Only plays while this much of the magazine is left, as fractions. Null always plays.</param>
/// <param name="Pitch">For the least and the most of that ammo.</param>
internal sealed record ShotSound( WarframeSound Sound, bool ForOwner, bool ForOthers, (float Min, float Max)? Clip, (float Min, float Max) Pitch );

/// <param name="Time">As a fraction of the reload.</param>
internal readonly record struct ReloadSound( float Time, WarframeSound Sound );

/// <summary>
/// The sounds of a weapon. The model that the game attaches to the hand lists those for its states, such as firing, and those for
/// the events of animations. The weapon itself has those for hits and slams.
/// </summary>
internal sealed class WeaponSounds
{
	/// <summary>Weapons without a reload animation of their own use these. They have the events of many weapons.</summary>
	static readonly string[] SharedReloads = ["/Lotus/Animations/Tenno/Movement/Pistol/Reload_anim.fbx", "/Lotus/Animations/Tenno/Movement/Rifle/Reload_anim.fbx"];

	/// <summary>Some guns have no sound for an empty magazine, but a gun that does nothing at all seems broken.</summary>
	const string SharedDryFire = "/Lotus/Sounds/Weapons/DryFire/DryFireRifle";

	readonly PackagesBin _packages;
	readonly SoundLibrary _library;
	readonly Dictionary<(string Name, int? Param), WarframeSound> _events = [];
	readonly SurfaceSounds _hits;

	/// <summary>All of these play with each shot.</summary>
	public ShotSound[] Shot { get; }
	public WarframeSound DryFire { get; }
	public WarframeSound Equip { get; }
	public ReloadSound[] Reload { get; } = [];
	/// <summary>For each shell of a gun that loads them one by one.</summary>
	public ReloadSound[] ReloadShell { get; } = [];
	/// <summary>After the last shell.</summary>
	public ReloadSound[] ReloadEnd { get; } = [];
	/// <summary>The start of the fall to a slam.</summary>
	public WarframeSound SlamStart { get; }
	public WarframeSound HeavySlamStart { get; }
	/// <summary>What the ground sounds like when it is hit.</summary>
	public WarframeSound Slam { get; }
	public WarframeSound HeavySlam { get; }

	public WeaponSounds( WarframeMount mount, SoundLibrary library, string weapon )
	{
		(_packages, _library) = (mount.PackagesBin, library);
		var lineage = Read( weapon );
		// The first model is the one that counts. The others are for other modes, and for the other hand.
		var models = FindAttachments( lineage ).Distinct().Select( Read ).ToList();
		var model = models.FirstOrDefault() ?? [];

		var states = model.Select( x => x.Properties["OnEnter"] ).FirstOrDefault( x => x is { Children.Count: > 0 } )?.Children.Where( Applies ).ToArray() ?? [];
		Shot = InState( "WS_FIRE" ).Select( ReadShot ).Where( x => x is not null ).ToArray();
		// Some guns only have sounds for the player, which are better than none for the others.
		if ( !Shot.Any( x => x.ForOthers ) ) Shot = Shot.Select( x => x with { ForOthers = true } ).ToArray();
		DryFire = InState( "WS_EMPTY_FIRE" ).Concat( InState( "WS_EMPTY" ) ).Select( x => library.Find( x["sound"].Value ) ).FirstOrDefault( x => x is not null ) ?? library.Find( SharedDryFire );
		Equip = library.Find( First( model, "_showSound" ) );
		bool melee = model.Any( x => x.Path.EndsWith( "/LotusMeleeWeaponAttachment", StringComparison.Ordinal ) );
		foreach ( var part in melee ? models : models.Take( 1 ) ) ReadEvents( part );
		(Reload, ReloadShell, ReloadEnd) = ReadReload( mount, lineage );

		SlamStart = library.Find( First( lineage, "QuickSlamStartSound" ) );
		HeavySlamStart = library.Find( First( lineage, "HeavySlamStartSound" ) );
		HeavySlam = FindSlam( lineage, "HeavySlam" );
		Slam = FindSlam( lineage, "MeleeSlam" ) ?? ForEvent( "SFXMeleeSlam", 0 ) ?? HeavySlam;
		_hits = new( _packages, library, melee ? First( lineage, "hitEffect" ) : null );

		IEnumerable<PropertyNode> InState( string state ) => states.Where( x => x["state"]?.Value == state );
	}

	/// <summary>The sound for an event of an animation, or null.</summary>
	public WarframeSound ForEvent( string name, int param ) => _events.GetValueOrDefault( (name, param) ) ?? _events.GetValueOrDefault( (name, null) );

	/// <summary>The sounds of a hit on one of the game's materials, such as METAL.</summary>
	public IEnumerable<WarframeSound> ForHit( string material ) => _hits.For( material );

	/// <param name="left">How much of the magazine is left, as a fraction.</param>
	public void PlayShot( SoundSource source, bool own, float left = 1 )
	{
		foreach ( var shot in Shot )
		{
			if ( !(own ? shot.ForOwner : shot.ForOthers) ) continue;
			float pitch = 1;
			if ( shot.Clip is { } clip )
			{
				if ( left < clip.Min || left > clip.Max ) continue;
				pitch = MathX.Remap( left, clip.Min, clip.Max, shot.Pitch.Min, shot.Pitch.Max );
			}
			source.Play( shot.Sound, own, pitch );
		}
	}

	List<(string Path, PropertyNode Properties)> Read( string path ) => _packages.Lineage( path ).Select( x => (x, PropertyNode.Parse( _packages.ReadText( x ) )) ).ToList();

	/// <summary>The value nearest to the asset itself, as an absolute path. Assets can have a key several times, of which some are empty.</summary>
	static string First( List<(string Path, PropertyNode Properties)> lineage, string key )
	{
		foreach ( var (path, properties) in lineage )
		{
			if ( properties.Descendants.FirstOrDefault( x => x.Name == key && PropertyNode.IsSet( x.Value ) ) is { } found ) return PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), found.Value );
		}
		return null;
	}

	/// <summary>The models that the weapon attaches to a character.</summary>
	IEnumerable<string> FindAttachments( List<(string Path, PropertyNode Properties)> lineage )
	{
		foreach ( var (path, properties) in lineage )
		{
			foreach ( var type in properties.Descendants.Where( x => x.Name == "Type" && PropertyNode.IsSet( x.Value ) ) )
			{
				var target = PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), type.Value );
				if ( _packages.Contains( target ) && _packages.Lineage( target ).Any( x => x.EndsWith( "/LotusWeaponAttachment", StringComparison.Ordinal ) || x.EndsWith( "/LotusMeleeWeaponAttachment", StringComparison.Ordinal ) ) ) yield return target;
			}
		}
	}

	/// <summary>Skips sounds for other fire modes, rooms and pairs of weapons.</summary>
	static bool Applies( PropertyNode entry )
		=> PropertyNode.IsSet( entry["sound"]?.Value )
			&& entry["activeBehaviorIndexIgnoreList"]?.Children.Any( x => x.Value == "0" ) != true
			&& entry["reverbCategory"]?.Value is null or "UNSPECIFIED" or "LARGE"
			&& entry["playerType"]?.Value != "PT_NPC"
			&& entry["weaponsWielded"]?.Value != "DUAL_WIELD_ONLY";

	ShotSound ReadShot( PropertyNode entry )
	{
		if ( _library.Find( entry["sound"].Value ) is not { } sound ) return null;
		var condition = entry["condition"]?.Value;
		var clip = entry["ignoreSoundIfAmmoClipRatioIsOutsideRange"]?.Number == 1 ? entry["ammoInClipRangeLimit"]?.Range : null;
		var pitch = entry["adjustPitchByAmmoInClip"]?.Number == 1 ? entry["ammoInClipPitchRange"]?.Range : null;
		return new( sound, condition != "RF_NON_OWNER", condition != "RF_OWNER", clip, pitch ?? (1, 1) );
	}

	void ReadEvents( List<(string Path, PropertyNode Properties)> model )
	{
		// A list replaces that of the parent, but some are only there to remove it from a mode.
		var lists = model.Select( x => x.Properties["OnAnimEvent"] ).Where( x => x?.Children.Any( Applies ) == true ).Take( 1 ).ToList();
		// Melee weapons of a kind share their events.
		if ( First( model, "OnAnimEventResource" ) is { } shared && _packages.Contains( shared ) ) lists.AddRange( Read( shared ).Select( x => x.Properties["OnAnimEvent"] ) );
		foreach ( var entry in lists.Where( x => x is not null ).SelectMany( x => x.Children ).Where( Applies ) )
		{
			// All animations have the events of the Incarnon mode, which this weapon isn't in.
			if ( entry["name"]?.Value is not { } name || name.Contains( "Incarnon" ) || _library.Find( entry["sound"].Value ) is not { } sound ) continue;
			_events.TryAdd( (name, entry["matchParam"]?.Number == 1 ? (int)(entry["param"]?.Number ?? 0) : null), sound );
		}
	}

	/// <summary>The weapon lists reload animations for all its modes, so this takes the one with the most sounds.</summary>
	(ReloadSound[], ReloadSound[], ReloadSound[]) ReadReload( WarframeMount mount, List<(string Path, PropertyNode Properties)> lineage )
	{
		var clips = lineage.SelectMany( x => x.Properties.Descendants.Where( y => y.Name == "animation" && PropertyNode.IsSet( y.Value ) ).Select( y => PackagesBin.ResolvePath( PackagesBin.FolderOf( x.Path ), y.Value ) ) )
			.Where( x => x.Contains( "Reload" ) ).Distinct().ToList();
		ReloadSound[] Best( IEnumerable<string> from ) => from.Select( SoundsOf ).MaxBy( x => x.Length ) ?? [];

		// Shells have an animation for the start, one that repeats and one for the end.
		var shell = Best( clips.Where( x => x.EndsWith( "Loop", StringComparison.Ordinal ) ) );
		var end = Best( clips.Where( x => x.EndsWith( "End", StringComparison.Ordinal ) ) );
		var reload = Best( clips.Where( x => !x.EndsWith( "Loop", StringComparison.Ordinal ) && !x.EndsWith( "End", StringComparison.Ordinal ) ) );
		if ( reload.Length == 0 && shell.Length == 0 ) reload = Best( SharedReloads );
		// Without an animation, a single recording is the whole reload.
		if ( reload.Length == 0 && shell.Length == 0 && _events.FirstOrDefault( x => x.Key.Name.Contains( "Reload" ) ).Value is { } whole ) reload = [new( 0, whole )];
		return (reload, shell, end);

		ReloadSound[] SoundsOf( string clip ) => TimedEvent.Read( _packages, mount.ModelHeaders, clip, x => _events.Keys.Any( y => y.Name == x ) )
			.Select( x => new ReloadSound( x.Time, ForEvent( x.Name, x.Param ) ) ).Where( x => x.Sound is not null ).ToArray();
	}

	/// <summary>The effect of a slam plays the sound, or has parts of which one does.</summary>
	WarframeSound FindSlam( List<(string Path, PropertyNode Properties)> lineage, string trigger )
	{
		foreach ( var (path, properties) in lineage )
		{
			// Older and newer versions of an effect are both there.
			var effects = properties["Slams"]?.Children.Where( x => x["TriggeringAnimEvent"]?.Value == trigger ).Select( x => x["Effect"]?["Type"]?.Value ).Where( PropertyNode.IsSet ) ?? [];
			foreach ( var effect in effects )
				if ( InEffect( PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), effect ), 3 ) is { } sound ) return sound;
		}
		return null;
	}

	WarframeSound InEffect( string path, int depth )
	{
		if ( depth == 0 || !_packages.Contains( path ) ) return null;
		var effect = Read( path );
		if ( _library.Find( First( effect, "Sound" ) ?? First( effect, "BurstSound" ) ) is { } sound ) return sound;
		return effect.SelectMany( x => x.Properties.Descendants.Where( y => y.Name == "Type" && PropertyNode.IsSet( y.Value ) ).Select( y => PackagesBin.ResolvePath( PackagesBin.FolderOf( x.Path ), y.Value ) ) )
			.Select( x => InEffect( x, depth - 1 ) ).FirstOrDefault( x => x is not null );
	}
}
