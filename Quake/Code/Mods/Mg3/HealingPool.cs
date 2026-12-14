namespace Quake.Mods.Mg3;

[Hide]
public sealed class HealingPool : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public float Amount { get; set; }
	[Property] public float Interval { get; set; }
	private TimeUntil next;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 || !Field.IsValid() ) return;
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player
				|| CampaignLoadout.Vitals( player ) is not { } health ) continue;
			float limit = System.Math.Min( 500, DamageRules.HealthLimit( health ) );
			if ( health.Health > 0 && health.Health < limit )
				health.Health = System.Math.Min( health.Health + Amount, limit );
			next = Interval;
			return;
		}
	}
}
