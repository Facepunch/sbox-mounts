using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What the packages say about how an enemy's weapon sounds. Most weapons have recordings that only enemies use.</summary>
internal sealed class NpcArmsScript
{
	readonly PackagesBin _packages;
	readonly List<(string Path, PropertyNode Properties)> _model = [];

	/// <summary>Whether the weapon has a model of its own. The claws of the infested do not, but inherit that of a blade.</summary>
	public bool HasModel => _model.Count > 0;
	/// <summary>All of these play with each shot, or with each attack of a melee weapon.</summary>
	public string[] Fire { get; }
	/// <summary>How much the pitch of a shot differs from one enemy to the next.</summary>
	public (float Min, float Max) FirePitch { get; } = (1, 1);
	/// <summary>After the last shot of a burst.</summary>
	public string[] Stop { get; }
	/// <summary>While a shot builds up.</summary>
	public string[] Charge { get; }
	public (string Folder, PropertyNode Node)[] ChargeEffects { get; }
	/// <summary>For the event with which most animations of players start a swing.</summary>
	public string[] Sweep { get; } = [];
	/// <summary>What the game attaches to the weapon for good, which also has pieces of the model.</summary>
	public (string Folder, PropertyNode Node)[] Attached { get; } = [];

	public NpcArmsScript( PackagesBin packages, string weapon )
	{
		_packages = packages;
		// An empty type replaces that of the parent.
		foreach ( var (path, properties) in Read( weapon ) )
		{
			if ( properties["THIRD_PERSON_ATTACHMENT"]?["MAIN_HAND"]?["Type"]?.Value is not { } type ) continue;
			if ( PropertyNode.IsSet( type ) ) _model = Read( PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), type ) );
			break;
		}

		var (folder, states) = Nearest( "OnEnter" );
		var fire = states.Where( x => x["state"]?.Value == "WS_FIRE" && HasSound( x ) ).ToArray();
		Fire = SoundsOf( folder, fire );
		if ( fire.FirstOrDefault( x => x["useRandomPitchSeed"]?.Number == 1 )?["randomPitchSeed"]?.Range is { } pitch ) FirePitch = pitch;
		var charge = states.Where( x => x["state"]?.Value == "WS_CHARGE" ).ToArray();
		Charge = SoundsOf( folder, charge.Where( HasSound ) );
		ChargeEffects = charge.SelectMany( x => x["effectsToCreate"]?.Children ?? [] ).Select( x => (folder, x) ).ToArray();
		var (stopFolder, stops) = Nearest( "OnFiringStopped" );
		Stop = SoundsOf( stopFolder, stops.Where( x => x["state"]?.Value == "WS_FIRE" && HasSound( x ) ) );
		var (partFolder, parts) = Nearest( "AutoSimChildren" );
		Attached = parts.Select( x => (partFolder, x) ).ToArray();

		foreach ( var (path, properties) in _model )
		{
			if ( properties["OnAnimEventResource"]?.Value is not { } shared || !PropertyNode.IsSet( shared ) ) continue;
			foreach ( var (owner, events) in Read( PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), shared ) ) )
			{
				if ( Sweep.Length == 0 ) Sweep = SoundsOf( PackagesBin.FolderOf( owner ), (events["OnAnimEvent"]?.Children ?? []).Where( x => x["name"]?.Value == "StartMeleeSweep" && (x["matchParam"]?.Number != 1 || x["param"]?.Number is null or 0) && Applies( x ) && HasSound( x ) ).Take( 1 ) );
			}
			break;
		}
	}

	List<(string Path, PropertyNode Properties)> Read( string path ) => _packages.Contains( path ) ? _packages.Lineage( path ).Select( x => (x, PropertyNode.Parse( _packages.ReadText( x ) )) ).ToList() : [];

	/// <summary>The nearest list with something in it, without what is not for enemies.</summary>
	(string Folder, PropertyNode[] Entries) Nearest( string key )
	{
		foreach ( var (path, properties) in _model )
			if ( properties[key] is { Children.Count: > 0 } list ) return (PackagesBin.FolderOf( path ), list.Children.Where( Applies ).ToArray());
		return ("/", []);
	}

	/// <summary>Skips what is for players, for whoever holds the weapon, and for other fire modes, rooms and pairs of weapons.</summary>
	static bool Applies( PropertyNode entry )
		=> entry["playerType"]?.Value != "PT_HUMAN"
			&& entry["condition"]?.Value != "RF_OWNER"
			&& entry["activeBehaviorIndexIgnoreList"]?.Children.Any( x => x.Value == "0" ) != true
			&& entry["reverbCategory"]?.Value is null or "UNSPECIFIED" or "LARGE"
			&& entry["weaponsWielded"]?.Value != "DUAL_WIELD_ONLY";

	static bool HasSound( PropertyNode entry ) => PropertyNode.IsSet( entry["sound"]?.Value );
	static string[] SoundsOf( string folder, IEnumerable<PropertyNode> entries ) => entries.Select( x => PackagesBin.ResolvePath( folder, x["sound"].Value ) ).ToArray();
}

/// <summary>Everything that an enemy's weapon plays, ready to use. All enemies of a kind share it.</summary>
internal sealed class NpcArmsData
{
	/// <summary>How long before and after the hit a swing goes on, for animations that do not say it. As fractions of them.</summary>
	const float SwingBefore = 0.15f, SwingAfter = 0.1f;

	static readonly Dictionary<(string Weapon, string Id), NpcArmsData> Cache = [];
	static WarframeMount _mount;

	/// <summary>The bone that holds the weapon.</summary>
	public string Bone { get; }
	/// <summary>Where the weapon is on that bone.</summary>
	public Transform Hand { get; } = global::Transform.Zero;
	public float Scale { get; }

	public WarframeSound[] Fire { get; }
	public (float Min, float Max) FirePitch { get; }
	public WarframeSound[] StopFire { get; }
	public WarframeSound[] Charge { get; }
	public WarframeSound[] Swing { get; }
	public SurfaceSounds HitSounds { get; }

	/// <summary>The flash, its smoke and the shell.</summary>
	public WeaponEffect[] Flash { get; } = [];
	public WeaponEffect[] Charging { get; }
	/// <summary>What is always there, like the sparks of a prod.</summary>
	public WeaponEffect[] Held { get; } = [];
	public WeaponEffect[] Swinging { get; } = [];
	/// <summary>Has an effect for each material.</summary>
	public string Hit { get; }
	/// <summary>From the weapon.</summary>
	public Vector3 Muzzle { get; }
	public FxTracerInfo Tracer { get; }
	/// <summary>When each melee attack swings, as fractions of its animation.</summary>
	public (float Start, float End)[] Sweeps { get; } = [];

	/// <summary>Returns null when the game does not have the weapon.</summary>
	public static NpcArmsData Find( WarframeMount mount, string weapon, NpcDefinition definition )
	{
		if ( _mount != mount )
		{
			_mount = mount;
			Cache.Clear();
		}
		if ( Cache.TryGetValue( (weapon, definition.Id), out var data ) ) return data;
		try
		{
			if ( mount.PackagesBin.Contains( weapon ) && WeaponEffects.Find( weapon ) is { } effects ) data = new( mount, weapon, definition, effects );
		}
		catch ( InvalidDataException e ) { Log.Warning( $"No effects for {weapon}: {e.Message}" ); }
		return Cache[(weapon, definition.Id)] = data;
	}

	NpcArmsData( WarframeMount mount, string weapon, NpcDefinition definition, WeaponEffects effects )
	{
		var script = new NpcArmsScript( mount.PackagesBin, weapon );
		var blueprint = NpcBlueprint.Read( mount.PackagesBin, definition );
		(Bone, Scale) = (blueprint.WeaponBone, blueprint.Scale);
		if ( blueprint.WeaponPiece is { } piece ) Hand = NpcModelLoader.ToTransform( new( piece.Position * Scale, piece.Rotation ) );

		Hit = effects.Hit;
		HitSounds = new( mount.PackagesBin, mount.Sounds, Hit );
		Fire = Sounds( script.Fire );
		FirePitch = script.FirePitch;
		StopFire = Sounds( script.Stop );
		Charge = Sounds( script.Charge );
		Charging = Effects( script.ChargeEffects );
		Swing = [];
		// The others would belong to the blade that is not shown.
		if ( !script.HasModel ) return;
		if ( !definition.IsMelee )
		{
			Flash = effects.Shot.Where( x => x.ForOthers ).ToArray();
			// The flash is at the end of the barrel, and shells come out behind it.
			if ( Flash.Length > 0 ) Muzzle = Flash.MaxBy( x => x.Place.Position.x ).Place.Position * Scale;
			Tracer = effects.Tracer;
			return;
		}
		Swing = Fire.Length > 0 ? Fire : Sounds( script.Sweep );
		Held = [.. effects.Held, .. Effects( script.Attached )];
		Swinging = effects.Swing is { } swing ? [.. effects.Trails, new( swing, null, global::Transform.Zero )] : effects.Trails;
		Sweeps = definition.Attacks.Select( ( _, i ) => ReadSweep( mount, definition, $"attack{i}" ) ).ToArray();

		WarframeSound[] Sounds( string[] paths ) => paths.Select( mount.Sounds.Find ).Where( x => x is not null ).ToArray();

		WeaponEffect[] Effects( (string Folder, PropertyNode Node)[] list ) => list.Select( x => (Placed: PlacedEffect.Read( x.Folder, x.Node ), Scale: x.Node["Scale"]?.Number ?? 1) )
			.Where( x => x.Placed is not null && mount.Effects.Find( x.Placed.Path )?.Kind is not (null or FxKind.Unknown or FxKind.Decoration or FxKind.Trail) )
			.Select( x => new WeaponEffect( x.Placed.Path, null, x.Placed.Offset ?? global::Transform.Zero, x.Scale ) ).ToArray();
	}

	static (float Start, float End) ReadSweep( WarframeMount mount, NpcDefinition definition, string attack )
	{
		var clip = definition.Clips().First( x => x.Name == attack ).Path;
		var events = TimedEvent.Read( mount.PackagesBin, mount.ModelHeaders, clip, x => x == "MeleeStart" );
		if ( events.Length == 0 ) return (definition.HitTime - SwingBefore, definition.HitTime + SwingAfter);
		float start = events.First( x => x.Name == "MeleeStart" ).Time;
		return (start, events.Where( x => x.Name == "MeleeEnd" && x.Time > start ).Select( x => x.Time ).FirstOrDefault( start + SwingAfter ));
	}
}
