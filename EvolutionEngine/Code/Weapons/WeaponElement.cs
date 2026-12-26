using System;

namespace EvolutionEngine;

/// <summary>What a weapon does to who it hits, besides the damage. In the game, mods give weapons an element.</summary>
internal enum Element
{
	None,
	Heat,
	Cold,
	Electricity,
	Toxin,
	Blast,
	Radiation,
	Gas,
	Magnetic,
	Viral,
	Corrosive,
	/// <summary>What sharp weapons do without an element.</summary>
	Slash
}

/// <summary>How the game shows an element.</summary>
/// <param name="Type">The game's name for the damage.</param>
/// <param name="Color">For its name on the screen.</param>
/// <param name="Burst">What shows when the status starts, or null.</param>
/// <param name="Status">What stays on the target, or null.</param>
/// <param name="Duration">Of the status, in seconds.</param>
/// <param name="Damage">What the status does each second, as a part of the weapon's damage.</param>
/// <param name="Sound">Plays when the status starts.</param>
internal sealed record ElementLook( string Type, Color Color, string Burst, string Status, float Duration, float Damage, string Sound )
{
	const string Procs = "/Lotus/Fx/Weapons/Procs/", Effects = "/Lotus/Fx/Gameplay/StatusEffects/", Sounds = "/Lotus/Sounds/Mods/Proc/";

	static readonly Dictionary<Element, ElementLook> All = new()
	{
		[Element.Heat] = new( "DT_FIRE", new( 1, 0.55f, 0.2f ), Procs + "Heat", Effects + "Immolating", 6, 0.5f, Sounds + "Heat/ProcHeat" ),
		[Element.Cold] = new( "DT_FREEZE", new( 0.6f, 0.85f, 1 ), Procs + "Cold", Effects + "Chilled", 6, 0, Sounds + "Cold/ProcCold" ),
		[Element.Electricity] = new( "DT_ELECTRICITY", new( 0.5f, 0.6f, 1 ), Procs + "Electricity", Effects + "Electrocuted", 6, 0.5f, Sounds + "Electricity/ProcElectricity" ),
		[Element.Toxin] = new( "DT_POISON", new( 0.45f, 0.9f, 0.3f ), Procs + "Toxin", Effects + "Poisoned", 6, 0.5f, Sounds + "Poison/ProcPoisonLocal" ),
		[Element.Blast] = new( "DT_EXPLOSION", new( 1, 0.75f, 0.45f ), Procs + "Blast", null, 0, 0, Sounds + "Explosion/ProcExplosion" ),
		[Element.Radiation] = new( "DT_RADIATION", new( 0.95f, 0.85f, 0.3f ), Procs + "Radiation", Effects + "Confused", 12, 0, Sounds + "Radiation/ProcRadiation" ),
		[Element.Gas] = new( "DT_GAS", new( 0.3f, 0.8f, 0.55f ), Procs + "Gas", null, 6, 0.5f, Sounds + "Gas/ProcGas" ),
		[Element.Magnetic] = new( "DT_MAGNETIC", new( 0.35f, 0.75f, 1 ), Procs + "Magnetic", Effects + "ShieldDamage", 6, 0, Sounds + "Magnetic/ProcMagnetic" ),
		[Element.Viral] = new( "DT_VIRAL", new( 0.4f, 0.9f, 0.8f ), Procs + "Viral", Effects + "Sickened", 6, 0, Sounds + "Viral/ProcViral" ),
		[Element.Corrosive] = new( "DT_CORROSIVE", new( 0.75f, 0.95f, 0.25f ), Procs + "Corrosive", Effects + "ArmorDamage", 8, 0, Sounds + "Corrosive/ProcCorrosive" ),
		[Element.Slash] = new( null, new( 0.9f, 0.3f, 0.25f ), null, Effects + "Bleeding", 6, 0.35f, Sounds + "Slash/ProcSlash" )
	};

	/// <summary>How many a player can choose from, without having none.</summary>
	public const int Choices = (int)Element.Corrosive;

	/// <summary>Null for none.</summary>
	public static ElementLook Of( Element element ) => All.GetValueOrDefault( element );

	/// <summary>What stays on the target. Machines don't bleed.</summary>
	public string StatusOn( bool isRobot ) => isRobot && Status == Effects + "Bleeding" ? Effects + "BleedingRobot" : Status;
}

/// <summary>
/// The element of a weapon, which the player who holds it chooses with the middle mouse button. Some hits then have a status effect
/// on who they hit. Without an element, sharp weapons can make their targets bleed.
/// </summary>
public sealed class WeaponElement : Component
{
	/// <summary>Without mods, few hits have an effect. Someone who chooses an element wants to see it.</summary>
	const float LeastChance = 0.3f;
	/// <summary>How long the name of the element is on the screen, in seconds.</summary>
	const float NameTime = 1.6f;
	/// <summary>How far a shot can start from the weapon that fired it, in inches.</summary>
	const float Reach = 100;
	/// <summary>A shotgun hits many times at once. For each target only one of those counts.</summary>
	const float Pause = 0.1f;

	/// <summary>The weapon's entry in Packages.bin.</summary>
	[Property] public string GamePath { get; set; }

	/// <summary>An <see cref="Element"/>. The engine can't send a type of this mount.</summary>
	[Sync] int Choice { get; set; }
	/// <summary>Projectiles that did not explode yet. Only the player who fired them knows.</summary>
	int _launched;
	BaseCombatWeapon _weapon;
	WeaponEffects _effects;
	TimeUntil _nameEnds;
	readonly Dictionary<GameObject, TimeSince> _struck = [];

	internal Element Element
	{
		get => (Element)Choice;
		set => Choice = (int)value;
	}

	WeaponEffects Effects => _effects ??= WeaponEffects.Find( GamePath );

	protected override void OnAwake() => _weapon = GetComponent<BaseCombatWeapon>( true );

	protected override void OnUpdate()
	{
		if ( !Active || IsProxy || GetComponentInParent<PlayerController>() is not { } holder || holder.IsProxy ) return;
		if ( Input.Pressed( "ToolMenu" ) )
		{
			Choice = (Choice + 1) % (ElementLook.Choices + 1);
			_nameEnds = NameTime;
		}
		if ( _nameEnds > 0 && Scene.Camera is { } camera ) DrawName( camera );
	}

	void DrawName( CameraComponent camera )
	{
		var color = (ElementLook.Of( Element )?.Color ?? Color.White).WithAlpha( MathF.Min( (float)_nameEnds * 2, 1 ) );
		var name = Element == Element.None ? "No element" : Element.ToString();
		float size = 28 * Screen.DesktopScale;
		var place = new Rect( 0, Screen.Height * 0.62f, Screen.Width, size * 2 );
		using var painter = camera.BeginHud();
		// The dark one is behind it, for in front of a bright sky.
		painter.TextStyle = new TextStyle( "Poppins", size, Color.Black.WithAlpha( color.a * 0.6f ) ) { FontWeight = 700, Alignment = TextFlag.Center };
		painter.Text( name, new Rect( place.Left + 2, place.Top + 2, place.Width, place.Height ) );
		painter.TextStyle = new TextStyle( "Poppins", size, color ) { FontWeight = 700, Alignment = TextFlag.Center };
		painter.Text( name, place );
	}

	/// <summary>The weapon that a shot came from, or null. The engine doesn't tell a tracer which one that was.</summary>
	internal static WeaponElement At( Scene scene, string path, Vector3 start )
		=> scene.GetAllComponents<WeaponElement>().Where( x => x.GamePath == path && x.DistanceTo( start ) < Reach ).MinBy( x => x.DistanceTo( start ) );

	float DistanceTo( Vector3 start ) => (_weapon?.WeaponModel is { } model && model.IsValid() && model.MuzzleGameObject.IsValid() ? model.MuzzleGameObject.WorldPosition : WorldPosition).Distance( start );

	/// <summary>For weapons whose projectile hits instead.</summary>
	internal void Launched() => _launched = IsProxy ? 0 : _launched + 1;

	/// <summary>A projectile of this kind of weapon exploded. Only the computer that fired it does something.</summary>
	internal static void Exploded( Scene scene, string path, Vector3 position, float radius )
	{
		if ( scene.GetAllComponents<WeaponElement>().FirstOrDefault( x => x.GamePath == path && !x.IsProxy && x._launched > 0 ) is not { } weapon ) return;
		weapon._launched--;
		foreach ( var target in scene.FindInPhysics( new Sphere( position, radius ) ) ) weapon.Strike( target, target.GetBounds().Center, null );
	}

	/// <summary>Something was hit. Decides whether that has a status effect. Only the computer that the weapon belongs to does this.</summary>
	internal void Strike( GameObject hit, Vector3 position, Surface surface )
	{
		if ( IsProxy || !hit.IsValid() || Effects is not { } effects ) return;
		if ( Characters.Find( hit ) is not { } target || target == GetComponentInParent<PlayerController>()?.GameObject ) return;
		if ( _struck.TryGetValue( target, out var since ) && since < Pause ) return;
		var element = Element;
		float chance = element == Element.None ? effects.StatusChance * effects.SlashShare : MathF.Max( effects.StatusChance, LeastChance );
		_struck[target] = 0;
		if ( Game.Random.Float() >= chance ) return;
		foreach ( var gone in _struck.Keys.Where( x => !x.IsValid() ).ToArray() ) _struck.Remove( gone );
		ShowStatus( target, (int)(element == Element.None ? Element.Slash : element), position, IsMetal( WeaponEffects.MaterialOf( surface, hit ) ) );
	}

	static bool IsMetal( string material ) => material.StartsWith( "METAL", StringComparison.OrdinalIgnoreCase ) || material.StartsWith( "ROBOTIC", StringComparison.OrdinalIgnoreCase );

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowStatus( GameObject target, int element, Vector3 position, bool isRobot )
	{
		if ( !target.IsValid() || ElementLook.Of( (Element)element ) is not { } look ) return;
		float damage = (_weapon is WarframeMelee melee ? melee.Damage : _weapon?.Ballistics.Damage ?? 0) * look.Damage;
		StatusEffect.Start( target, (Element)element, position, isRobot, damage, GetComponentInParent<PlayerController>()?.GameObject, GameObject );
	}
}
