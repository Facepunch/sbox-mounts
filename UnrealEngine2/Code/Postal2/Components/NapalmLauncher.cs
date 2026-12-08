using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class NapalmLauncher : CanisterLauncher
{
	protected override void Launch( GameObject round, Vector3 direction, Vector3 ownerVelocity, bool secondary ) =>
		round.GetComponent<NapalmCanister>().Launch( Attacker, direction, ownerVelocity, !secondary );
}
