using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A KF ammunition class's reserve. While playing Sandbox, <c>killingfloor_maxammo</c> replaces KF's carry limit
/// (<c>MaxAmmo</c>), as <c>gmod_maxammo</c> does for the HL2 mount. Zero keeps KF's own limit.
/// </summary>
public sealed class KfAmmoResource : BaseAmmoResource
{
	public const string Variable = "killingfloor_maxammo";

	[ConVar( Variable, ConVarFlags.Server | ConVarFlags.Replicated, Max = 99999,
		Help = "Override Killing Floor ammo limits in Sandbox. Zero uses each ammo type's KF carry limit." )]
	public static int MaxAmmo { get; set; } = 9999;

	static bool OverrideEnabled => MaxAmmo > 0 && Game.Ident == "facepunch.sandbox";

	public override int MaxReserve
	{
		get => OverrideEnabled ? System.Math.Min( MaxAmmo, 99999 ) : base.MaxReserve;
		set => base.MaxReserve = value;
	}
}
