using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>An effect with its place on the weapon.</summary>
/// <param name="Bone">Null for the weapon's model itself.</param>
/// <param name="Place">From the bone or the model.</param>
/// <param name="Scale">Of its size.</param>
/// <param name="Chance">From 0 to 1.</param>
/// <param name="ForOwner">Whether the player who holds the weapon sees it.</param>
/// <param name="ForOthers">Whether everyone else does.</param>
internal readonly record struct WeaponEffect( string Path, string Bone, Transform Place, float Scale = 1, float Chance = 1, bool ForOwner = true, bool ForOthers = true )
{
	public bool Shows( bool own ) => (own ? ForOwner : ForOthers) && (Chance >= 1 || Game.Random.Float() < Chance);
}

/// <summary>The light of a sight, which is there while the player aims.</summary>
/// <param name="End">What shows where it ends, or null.</param>
/// <param name="Reach">In metres.</param>
/// <param name="Sound">For when it goes on, or null. Only the player who aims hears it.</param>
internal sealed record WeaponLaser( WeaponEffect Beam, string End, float Reach, string Sound );

/// <summary>What a weapon launches instead of hitting at once.</summary>
/// <param name="Trail">What moves along with it.</param>
/// <param name="DieEffect">Its explosion, or null.</param>
internal sealed record WeaponProjectile( WeaponEffect[] Trail, string DieEffect );

/// <summary>
/// The effects of a weapon. The model that the game attaches to the hand has those of a shot or the trails of a blade, and those for
/// its states and for the events of animations. The weapon itself has those for hits and slams.
/// </summary>
internal sealed class WeaponEffects
{
	static readonly Dictionary<string, WeaponEffects> Cache = [];
	static WarframeMount _mount;

	readonly PackagesBin _packages;
	readonly string _weapon;
	readonly Dictionary<string, string> _events = [];

	/// <summary>All of these play with each shot: the flash, its smoke and the shell.</summary>
	public WeaponEffect[] Shot { get; } = [];
	public WeaponEffect[] Reload { get; } = [];
	/// <summary>Null for most weapons.</summary>
	public WeaponLaser Laser { get; }
	/// <summary>Those that are there for as long as someone holds the weapon.</summary>
	public WeaponEffect[] Held { get; } = [];
	/// <summary>Ribbons behind the blade, for swings of the right hand.</summary>
	public WeaponEffect[] Trails { get; } = [];
	/// <summary>The other end of a staff has its own, for swings of the left hand. Empty when both hands have the same.</summary>
	public WeaponEffect[] LeftTrails { get; } = [];
	/// <summary>Plays with each swing.</summary>
	public string Swing { get; }
	public string Thrust { get; }
	/// <summary>Has an effect for each material.</summary>
	public string Hit { get; }
	public WeaponEffect? Slam { get; }
	public WeaponEffect? HeavySlam { get; }
	/// <summary>Null for guns that hit at once.</summary>
	public WeaponProjectile Projectile { get; }

	/// <summary>How often a hit has a status effect, from 0 to 1.</summary>
	public float StatusChance { get; }
	/// <summary>How much of the damage is from cutting, from 0 to 1.</summary>
	public float SlashShare { get; }
	/// <summary>By the game's name for the damage: the flash of a gun, and the ribbon, the swing and the hit of a melee weapon.</summary>
	readonly Dictionary<string, WeaponEffect> _flashes = [];
	readonly Dictionary<string, string> _elementTrails = [], _elementSwings = [], _elementHits = [];

	public WeaponEffects( PackagesBin packages, string weapon )
	{
		(_packages, _weapon) = (packages, weapon);
		var stats = new WeaponStats( packages, weapon );
		var lineage = Read( weapon );
		var model = FindAttachment( lineage ) is { } attachment ? Read( attachment ) : [];
		bool melee = model.Any( x => x.Path.EndsWith( "/LotusMeleeWeaponAttachment", System.StringComparison.Ordinal ) );

		(StatusChance, SlashShare) = (stats.StatusChance, stats.SlashShare);
		Hit = stats.HitEffect ?? First( lineage, "hitEffect" );
		var parts = ReadParts( model, "AutoSimChildren" );
		var states = model.Select( x => (x.Path, List: x.Properties["OnEnter"]) ).FirstOrDefault( x => x.List is { Children.Count: > 0 } );
		if ( melee )
		{
			var trails = parts.Where( x => x.Data.Kind == FxKind.Trail && x.Data.Text( "Tag" ) != "BlockingTrail" ).ToArray();
			Trails = trails.Where( x => x.Data.Text( "Tag" ) != "1" ).Select( x => x.Effect ).ToArray();
			LeftTrails = trails.Where( x => x.Data.Text( "Tag" ) == "1" ).Select( x => x.Effect ).ToArray();
			Swing = First( model, "SwingEffect" );
			Thrust = First( model, "ThrustEffect" );
			Held = InState( "WS_EQUIP" );
			Slam = ReadSlam( lineage, "MeleeSlam" );
			HeavySlam = ReadSlam( lineage, "HeavySlam" ) ?? Slam;
			ReadEvents( model );
			ReadElements( model, "ElementalTrails", _elementTrails );
			ReadElements( model, "ElementalSwingEffects", _elementSwings );
			ReadElements( lineage, "ElementalImpactEffects", _elementHits );
			return;
		}
		foreach ( var (owner, properties) in model )
			foreach ( var node in properties["ElementalEffects"]?.Children ?? [] )
				if ( ReadPart( owner, node, null ) is { } flash ) _flashes.TryAdd( node.Name, flash.Effect );
		Laser = ReadLaser( model, parts );
		// The others are parts of the model, such as its magazine.
		Shot = [.. parts.Where( x => IsShown( x.Data.Kind ) ).Select( x => x.Effect ), .. InState( "WS_FIRE" )];
		Reload = InState( "WS_RELOAD" );
		if ( stats.ProjectilePath is { } path && _packages.Contains( path ) )
		{
			var trail = ReadParts( Read( path ), "AutoSimChildren" ).Where( x => IsShown( x.Data.Kind ) || x.Data.Kind == FxKind.Trail ).Select( x => x.Effect );
			Projectile = new( trail.ToArray(), new FxData( _packages, path ).Link( "DieEffect" ) );
		}

		WeaponEffect[] InState( string state ) => (states.List?.Children ?? []).Where( x => x["state"]?.Value == state && Applies( x ) )
			.SelectMany( x => (x["effectsToCreate"]?.Children ?? []).Select( y => ReadPart( states.Path, y, x["condition"]?.Value ) ) )
			.Where( x => x is not null ).Select( x => x.Value.Effect ).ToArray();
	}

	/// <summary>The flash that an element adds to a shot, or null.</summary>
	public WeaponEffect? FlashOf( string element ) => element is not null && _flashes.TryGetValue( element, out var flash ) ? flash : null;
	/// <summary>What an element adds to a melee weapon. Each can be null.</summary>
	public (string Trail, string Swing, string Hit) MeleeOf( string element )
		=> element is null ? default : (_elementTrails.GetValueOrDefault( element ), _elementSwings.GetValueOrDefault( element ), _elementHits.GetValueOrDefault( element ));

	void ReadElements( List<(string Path, PropertyNode Properties)> lineage, string key, Dictionary<string, string> found )
	{
		foreach ( var (path, properties) in lineage )
			foreach ( var node in properties[key]?.Children ?? [] )
				if ( PropertyNode.IsSet( node.Value ) && PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), node.Value ) is var effect && _packages.Contains( effect ) ) found.TryAdd( node.Name, effect );
	}

	/// <summary>A sight has a beam that a script points at what the player aims at.</summary>
	static WeaponLaser ReadLaser( List<(string Path, PropertyNode Properties)> model, List<(WeaponEffect Effect, FxData Data)> parts )
	{
		foreach ( var (effect, data) in parts )
		{
			if ( data.Kind != FxKind.Beam || data["ScriptInstance"] is not { } script || script["Script"]?.Value?.EndsWith( "/AimingLaser.lua", System.StringComparison.Ordinal ) != true ) continue;
			string sound = null;
			foreach ( var (path, properties) in model )
				if ( sound is null && properties["OnEnterAimResponses"]?.Children.Select( x => x["sound"]?.Value ).FirstOrDefault( PropertyNode.IsSet ) is { } name ) sound = PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), name );
			return new( effect, First( model, "_endPointType" ), script["_maxRange"]?.Number is > 0 and var reach ? reach : 40, sound );
		}
		return null;
	}

	/// <summary>The effects of a weapon, which are read once. Null without the game.</summary>
	public static WeaponEffects Find( string weapon )
	{
		if ( Mount is not { } mount || string.IsNullOrEmpty( weapon ) ) return null;
		if ( _mount != mount )
		{
			_mount = mount;
			Cache.Clear();
		}
		if ( Cache.TryGetValue( weapon, out var effects ) ) return effects;
		return Cache[weapon] = mount.PackagesBin.Contains( weapon ) ? new( mount.PackagesBin, weapon ) : null;
	}

	static WarframeMount Mount => Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount is { IsMounted: true } mount ? mount : null;

	/// <summary>What flies from the muzzle to the target, or null.</summary>
	public FxTracerInfo Tracer => Mount is { } mount ? FxTracerInfo.Read( mount, _weapon ) : null;

	/// <summary>The effect for an event of an animation, or null.</summary>
	public string ForEvent( string name ) => _events.GetValueOrDefault( name );

	/// <summary>Whether the game shows something for a hit on a material, and whether it says what mark a hit leaves, which can be none.</summary>
	public (bool Impact, bool Mark) HitOn( string material )
	{
		if ( Mount?.Effects.Find( Hit ) is not { } hit ) return default;
		var own = hit[$"Create:{material}"];
		if ( own is null ) (own, material) = (hit["Create:DEFAULT"], "DEFAULT");
		return PropertyNode.IsSet( own?.Value ) ? (true, hit[$"Decal:{material}"] is not null) : default;
	}

	/// <summary>The game's name for the material of something that is hit.</summary>
	public static string MaterialOf( Surface surface, GameObject target )
	{
		if ( (NpcBodyData.MaterialOf( target ) ?? SurfaceSounds.MaterialOf( surface )) is { } material ) return material;
		// Characters don't always have a surface.
		return target.IsValid() && (target.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not null || target.GetComponentInParent<PlayerController>() is not null) ? "FLESH" : "DEFAULT";
	}

	static bool IsShown( FxKind kind ) => kind is FxKind.Spawner or FxKind.Particles or FxKind.GpuParticles or FxKind.ParticleCaster or FxKind.LensFlare or FxKind.Light;

	List<(string Path, PropertyNode Properties)> Read( string path ) => _packages.Lineage( path ).Select( x => (x, PropertyNode.Parse( _packages.ReadText( x ) )) ).ToList();

	static string First( List<(string Path, PropertyNode Properties)> lineage, string key )
	{
		foreach ( var (path, properties) in lineage )
			if ( properties.Descendants.FirstOrDefault( x => x.Name == key && PropertyNode.IsSet( x.Value ) ) is { } found ) return PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), found.Value );
		return null;
	}

	/// <summary>The first model that the weapon attaches to a character. The others are for other modes, and for the other hand.</summary>
	string FindAttachment( List<(string Path, PropertyNode Properties)> lineage )
	{
		foreach ( var (path, properties) in lineage )
		{
			foreach ( var type in properties.Descendants.Where( x => x.Name == "Type" && PropertyNode.IsSet( x.Value ) ) )
			{
				var target = PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), type.Value );
				if ( _packages.Contains( target ) && _packages.Lineage( target ).Any( x => x.EndsWith( "/LotusWeaponAttachment", System.StringComparison.Ordinal ) || x.EndsWith( "/LotusMeleeWeaponAttachment", System.StringComparison.Ordinal ) ) ) return target;
			}
		}
		return null;
	}

	/// <summary>Skips what is for other fire modes and for pairs of weapons.</summary>
	static bool Applies( PropertyNode entry )
		=> entry["activeBehaviorIndexIgnoreList"]?.Children.Any( x => x.Value == "0" ) != true && entry["playerType"]?.Value != "PT_NPC" && entry["weaponsWielded"]?.Value != "DUAL_WIELD_ONLY";

	/// <summary>The nearest list counts, because it replaces that of the parent.</summary>
	List<(WeaponEffect Effect, FxData Data)> ReadParts( List<(string Path, PropertyNode Properties)> lineage, string key )
	{
		foreach ( var (path, properties) in lineage )
			if ( properties[key] is { } list ) return list.Children.Select( x => ReadPart( path, x, null ) ).Where( x => x is not null ).Select( x => x.Value ).ToList();
		return [];
	}

	(WeaponEffect Effect, FxData Data)? ReadPart( string owner, PropertyNode node, string condition )
	{
		if ( node?["Type"]?.Value is not { } type || !PropertyNode.IsSet( type ) ) return null;
		var path = PackagesBin.ResolvePath( PackagesBin.FolderOf( owner ), type );
		if ( !_packages.Contains( path ) ) return null;
		var bone = node["BoneName"]?.Value;
		var place = new Transform( FxSpace.Position( FxData.NumbersOf( node["LocalPosition"] ) ), FxSpace.Turn( FxData.NumbersOf( node["LocalRotation"] ) ) );
		return (new( path, PropertyNode.IsSet( bone ) ? bone : null, place, node["Scale"]?.Number ?? 1, (node["Chance"]?.Number ?? 255) / 255, condition != "RF_NON_OWNER", condition != "RF_OWNER" ), new( _packages, path ));
	}

	WeaponEffect? ReadSlam( List<(string Path, PropertyNode Properties)> lineage, string trigger )
	{
		foreach ( var (path, properties) in lineage )
			foreach ( var slam in properties["Slams"]?.Children.Where( x => x["TriggeringAnimEvent"]?.Value == trigger ) ?? [] )
				if ( ReadPart( path, slam["Effect"], null ) is { } found ) return found.Effect;
		return null;
	}

	/// <summary>Melee weapons of a kind share their events, which come after those of the weapon itself.</summary>
	void ReadEvents( List<(string Path, PropertyNode Properties)> model )
	{
		var lists = model.ToList();
		if ( First( model, "OnAnimEventResource" ) is { } shared && _packages.Contains( shared ) ) lists.AddRange( Read( shared ) );
		foreach ( var (path, properties) in lists )
		{
			foreach ( var entry in properties["OnAnimEvent"]?.Children ?? [] )
			{
				if ( entry["name"]?.Value is { } name && PropertyNode.IsSet( entry["attachEffect"]?.Value ) && Applies( entry ) )
					_events.TryAdd( name, PackagesBin.ResolvePath( PackagesBin.FolderOf( path ), entry["attachEffect"].Value ) );
			}
		}
	}
}
