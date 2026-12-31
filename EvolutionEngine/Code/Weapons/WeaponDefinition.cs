using System;

namespace EvolutionEngine;

/// <summary>
/// What the game's files don't say about a weapon: how to hold it and which of its triangles move. Points are
/// in the space of its model, in inches with x to the front and z up.
/// </summary>
/// <param name="Name">The name in the mount's paths.</param>
/// <param name="GamePath">The weapon's entry in Packages.bin, for its stats and name.</param>
/// <param name="AssetPath">Its model.</param>
/// <param name="Grip">Goes where the host has its trigger, or its hand for a melee weapon.</param>
internal sealed record WeaponDefinition( string Name, WeaponHost Host, string GamePath, string AssetPath, Vector3 Grip )
{
	public Vector3 Muzzle { get; init; }
	public Vector3 EjectionPort { get; init; }
	/// <summary>The top of the weapon at its centre, which gets the target on it while aiming.</summary>
	public float SightHeight { get; init; }

	/// <summary>Picks what to show by part. Null shows the whole model.</summary>
	public Func<int, bool> Parts { get; init; }
	/// <summary>Pieces that follow a bone of the host. The bone's name is also the suffix of the piece's model.</summary>
	public (string Bone, Func<int, Vector3, bool> Filter)[] MovingPieces { get; init; } = [];
	/// <summary>Whether the filters get the centre of a triangle instead of that of a connected piece.</summary>
	public bool FilterByTriangle { get; init; }
	/// <summary>The model and place of a magazine that is not part of the weapon's model. It follows the host's magazine.</summary>
	public (string AssetPath, Transform Placement)? Magazine { get; init; }

	/// <summary>How far the left hand is from where the host has it. Short guns end before the host's handguard does.</summary>
	public Vector3 LeftHand { get; init; }

	/// <summary>Some melee weapons are not as large as their models. This is the MeshScale of the game's attachment.</summary>
	public float Scale { get; init; } = 1;
	/// <summary>The model of a second melee weapon, for the left hand.</summary>
	public string OffHand { get; init; }
	/// <summary>The animation of a character that stands still with such a weapon.</summary>
	public string HoldClip { get; init; }

	public string ModelPath => $"models/weapons/{Name}";
	public string WeaponPath => $"entities/weapons/{Name}.prefab";
	public string ViewPath => $"entities/parts/{Name}_vm.prefab";
	public string WorldPath => $"entities/parts/{Name}_wm.prefab";
	public string TracerPath => $"entities/parts/{Name}_tracer.prefab";
	public string ProjectilePath => $"entities/parts/{Name}_projectile.prefab";

	public bool IsMelee => Host == WeaponHost.Melee;
	/// <summary>The weapon's place in the host's view model.</summary>
	public Transform OnViewModel => new( Host.Grip - Grip );
	public Transform OnWorldModel => Host.ViewToWorld.ToWorld( OnViewModel );
	/// <summary>Lowers the weapon while aiming, so its sights are in front of the eye.</summary>
	public Vector3 AimOffset => new( 0, 0, Host.SightHeight - SightHeight - OnViewModel.Position.z );

	public bool Shows( int part ) => Parts is null || Parts( part );
	public bool IsFixed( int part, Vector3 center ) => Shows( part ) && !MovingPieces.Any( x => x.Filter( part, center ) );
}
