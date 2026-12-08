namespace Doom.LegacyOfRust;

public sealed class Banshee : Monster
{
	[Property] public float UnitScale { get; set; }
	protected override float CorpseLifetime => 28f / 35;
	private TimeUntil nextCry;

	internal override int Frame( int tic, bool moving ) => PainUntil > 0 ? 3 : moving ? tic / 6 % 3 : tic / 10 % 2;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || Health <= 0 ) return;
		if ( !Enemy.IsValid() ) nextCry = 36f / 35;
		else if ( nextCry <= 0 )
		{
			PlayAlert();
			nextCry = 36f / 35;
		}
	}

	internal void Detonate()
	{
		if ( Health <= 0 ) return;
		var damage = Explosion( GameObject, WorldPosition, 100 );
		RadiusDamage.ApplyDamage( new Sphere( WorldPosition, 8 * UnitScale ), damage, 0, ignore: GameObject );
		((IDamageable)this).OnDamage( damage );
	}

	protected override GameObject CreateRagdoll()
	{
		var corpse = base.CreateRagdoll();
		if ( Networking.IsHost && corpse.IsValid() ) _ = ExplodeOnDeath( corpse, GameObject.GetBounds().Center - WorldPosition, UnitScale );
		return corpse;
	}

	private static async Task ExplodeOnDeath( GameObject corpse, Vector3 centerOffset, float scale )
	{
		await GameTask.DelaySeconds( 4f / 35 );
		if ( !corpse.IsValid() ) return;
		var center = corpse.WorldPosition + centerOffset;
		RadiusDamage.ApplyDamage( new Sphere( center, 128 * scale ), Explosion( corpse, center, 128 ), 0 );
	}

	private static DamageInfo Explosion( GameObject source, Vector3 position, float damage )
	{
		var hit = new DamageInfo { Attacker = source, Weapon = source, Damage = damage, Position = position, Origin = position };
		hit.Tags.Add( "explosion" );
		return hit;
	}
}

public sealed class BansheeAttack : MonsterAttack
{
	public override void PrimaryAttack()
	{
		if ( Networking.IsHost && Holder is Banshee banshee ) banshee.Detonate();
	}
}
