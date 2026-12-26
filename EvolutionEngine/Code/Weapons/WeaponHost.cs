using System;

namespace EvolutionEngine;

/// <summary>
/// A weapon of the Sandbox game whose hands, animations and behaviour a Warframe weapon borrows. Points are in
/// the space of its view model, in inches.
/// </summary>
/// <param name="Prefab">The weapon's prefab without its extension. Its view and world models are beside it.</param>
/// <param name="Grip">The middle of the trigger, or of the grip of a melee weapon.</param>
/// <param name="SightHeight">Where the eye is while aiming.</param>
internal sealed record WeaponHost( string Prefab, Vector3 Grip, float SightHeight = 0 )
{
	/// <summary>The world model can have another origin than the view model.</summary>
	public Transform ViewToWorld { get; init; } = Transform.Zero;
	/// <summary>Whether its class has an AimOffset for lining up iron sights.</summary>
	public bool HasIronSights => SightHeight > 0;

	public static readonly WeaponHost Pistol = new( "weapons/usp/usp", new Vector3( -0.1f, 0, 3.3f ), 5.3f );
	public static readonly WeaponHost HeavyPistol = new( "weapons/colt1911/colt1911", new Vector3( -0.45f, 0, 3.2f ), 5.1f ) { ViewToWorld = new( new Vector3( -0.355f, 0, 0 ) ) };
	public static readonly WeaponHost Revolver = new( "weapons/revolver/revolver", new Vector3( -1, 0, 3 ), 5.6f );
	/// <summary>
	/// Also for submachine guns and automatic shotguns. The pistols and the shotgun only fire once per click, and
	/// the MP5 has a grenade launcher and no iron sights.
	/// </summary>
	public static readonly WeaponHost Rifle = new( "weapons/m4a1/m4a1", new Vector3( -0.6f, 0, 5.2f ), 9.6f );
	public static readonly WeaponHost Shotgun = new( "weapons/shotgun/shotgun", new Vector3( -0.4f, 0, 4.1f ), 7.2f ) { ViewToWorld = new( new Vector3( -5.137f, 0, 0 ) ) };
	/// <summary>Has a scope overlay instead of iron sights.</summary>
	public static readonly WeaponHost Sniper = new( "weapons/sniper/sniper", new Vector3( -4.6f, 0, 4.3f ) );
	public static readonly WeaponHost Launcher = new( "weapons/rpg/rpg", new Vector3( 9.7f, 0, 3.6f ) );
	/// <summary>Its world model faces the other way.</summary>
	public static readonly WeaponHost Melee = new( "weapons/crowbar/crowbar", new Vector3( 1.05f, 0, 8.1f ) ) { ViewToWorld = new( new Vector3( 2.02f, 0, 0 ), Rotation.FromYaw( 180 ) ) };
}
