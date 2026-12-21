namespace Quake.Mods.Copper;

[Hide]
public sealed class HurtField : Component
{
	[Property] public BoxCollider Field { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public bool Lethal { get; set; }
	[Property] public bool SuitProtects { get; set; }
	[Property] public bool IgnoreMonsters { get; set; }
	internal bool Locked { get; set; }

	private TimeUntil nextDamage;
	private readonly List<Collider> touching = [];
	private readonly HashSet<IDamageable> victims = [];

	public void Arm()
	{
		if ( Networking.IsHost && Field.IsValid() ) Field.Enabled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Locked || nextDamage > 0 || !Field.IsValid() || !Field.Enabled ) return;
		touching.Clear();
		victims.Clear();
		Field.GetTouching( touching );
		foreach ( var other in touching )
		{
			if ( !other.IsValid() || other.IsTrigger || other.GetComponentInParent<IDamageable>() is not { Health: > 0 } target
				|| target is not Component actor || !victims.Add( target ) ) continue;
			if ( actor.GetComponent<PlayerController>() is { } player && player.Body.IsValid() && player.Body.Tags.Has( "noclip" ) ) continue;
			if ( IgnoreMonsters && actor is Sandbox.Npcs.BaseNpc || SuitProtects && actor.GetComponent<Biosuit>() is { Effective: true } ) continue;

			float amount = Damage;
			if ( Lethal )
			{
				var armor = actor.GetComponent<Armor>();
				float saved = armor.IsValid() ? System.MathF.Min( armor.Points, target.Health / ArmorSuit.Absorption( armor.Grade ) ) : 0;
				amount = target.Health + saved + 5;
			}
			target.OnDamage( new DamageInfo( amount, GameObject, GameObject ) { Position = actor.WorldPosition } );
			nextDamage = Interval;
		}
	}
}
