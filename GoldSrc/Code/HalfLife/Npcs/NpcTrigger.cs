namespace GoldSrc.HalfLife;

[Hide]
public sealed class NpcTrigger : Component, Component.IDamageable.IEvents
{
	public enum Condition { Damage = 2, Death = 4, SeePlayer = 10 }

	[Property] public Condition When { get; set; }
	[Property] public string Target { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || When != Condition.SeePlayer ) return;
		var npc = GetComponent<Npc>();
		if ( npc is { Health: > 0 } && npc.Senses?.FindNearestVisible( "player" ).IsValid() == true )
			Fire( GameObject );
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		if ( damage.AcceptedDamage > 0 && When == Condition.Damage ) Fire( damage.Victim );
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( When == Condition.Death ) Fire( death.Victim );
	}

	void Fire( GameObject victim )
	{
		if ( !Enabled || !Networking.IsHost || victim != GameObject || string.IsNullOrEmpty( Target ) ) return;
		Enabled = false;
		GetComponent<Maps.Monster>()?.FireNamedTarget( Target );
	}
}
