namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class EmpathyShield : Powerup
{
	internal static readonly ArtifactItem Item = new( Artifact.EmpathyShield, player => player.GetOrAddComponent<EmpathyShield>(), "Empathy Shields", "progs/empathy.mdl",
		"items/empathy_shields.prefab", "hipitems/empathy", "items/suit2", "hipitems/empathy2" );
	private TimeUntil nextSound;

	internal void Reflect( IDamageable.DamageEvent hit )
	{
		var attacker = hit.Instigator;
		var inflictor = hit.DamageInfo.Weapon.IsValid() ? hit.DamageInfo.Weapon : attacker;
		if ( attacker != GameObject && !(inflictor.IsValid() && inflictor.GetComponent<EmpathyShield>() is { Effective: true }) )
		{
			hit.AcceptedDamage *= 0.5f;
			if ( attacker.IsValid() && attacker.GetComponent<IDamageable>() is { } target )
				target.OnDamage( new DamageInfo( hit.AcceptedDamage, GameObject, GameObject )
					{ Origin = WorldPosition, Position = attacker.WorldPosition } );
		}
		if ( EffectSound is null || nextSound > 0 ) return;
		nextSound = 0.5f;
		MapAudio.Play( EffectSound, WorldPosition );
	}
}
