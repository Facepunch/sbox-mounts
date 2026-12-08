using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class SeveredHeadBlood : LoosePartBlood, Component.IDamageable
{
	[Property] public MountedPawn.HeadBurstSettings Burst { get; set; }

	internal static bool CanBurst( DamageInfo hit )
	{
		if ( !hit.Attacker.IsValid() || !hit.Tags.HasAny( "bullet", "buckshot" ) ) return false;
		var gun = hit.Weapon?.GetComponent<Weapons.Firearm>();
		float range = gun is Weapons.Rifle || hit.Tags.HasAny( "double_shell", "super_rifle" ) || gun is { PistolHeadMultiplier: > 1 } ? 99999
			: hit.Tags.Has( "buckshot" ) ? 300 : gun is { PistolHeadMultiplier: 0 } ? 0 : 70;
		return hit.Position.Distance( hit.Attacker.WorldPosition ) < range * Units.InchesPerUnit;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || hit.Damage <= 0 ) return;
		if ( CanBurst( hit ) )
		{
			MountedPawn.BurstHead( Burst, hit.Position );
			GameObject.Destroy();
		}
		else if ( PawnBlood.MakesBlood( hit ) )
			PawnBlood.Impact( Effect, GameObject, WorldPosition, hit.Position, Vector3.Zero, hit.Impulse ?? hit.Position - hit.Origin, false );
	}
}
