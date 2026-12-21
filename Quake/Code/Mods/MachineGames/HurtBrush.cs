namespace Quake.Mods.MachineGames;

[Hide]
public sealed class HurtBrush : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public bool Active { get; set; }
	private TimeUntil nextDamage;
	private readonly List<Collider> touching = [];

	public void Toggle()
	{
		if ( !Networking.IsHost ) return;
		Active = !Active;
		nextDamage = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Active || nextDamage > 0 || !Field.IsValid() ) return;
		touching.Clear();
		Field.GetTouching( touching );
		foreach ( var other in touching )
		{
			if ( !other.IsValid() || other.IsTrigger ) continue;
			if ( !other.GetComponentInParent<PlayerController>().IsValid()
				&& other.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not { Health: > 0 } ) continue;
			if ( other.GetComponentInParent<IDamageable>() is not { } target ) continue;
			target.OnDamage( new DamageInfo( Damage, GameObject, GameObject ) { Position = other.FindClosestPoint( WorldPosition ) } );
			nextDamage = Interval;
			return;
		}
	}
}
