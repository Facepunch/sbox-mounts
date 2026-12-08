using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Doom;

public abstract class Monster : BaseCombatNpc
{
	internal static BBox Hull( BoxCollider box ) => new( box.Center - box.Scale / 2, box.Center + box.Scale / 2 );
	internal GameObject Enemy => (ActiveSchedule as CombatEngageSchedule)?.Target;
	[Property] public int PainChance { get; set; }
	[Property] public SoundEvent PainSound { get; set; }
	[Sync( SyncFlags.FromHost )] protected TimeUntil PainUntil { get; set; }
	protected virtual int PainTics => 6;
	protected virtual void OnPain() { }
	internal abstract int Frame( int tic, bool moving );

	[Property] public SoundEvent[] AlertSounds { get; set; } = [];
	protected void PlayAlert()
	{
		if ( AlertSounds is { Length: > 0 } ) MapAudio.Play( Game.Random.FromArray( AlertSounds ), WorldPosition );
	}

	[Property] public bool Ambush { get; set; }
	private float? originalView;
	private GameObject lastEnemy;

	protected override BaseSchedule SelectSchedule()
	{
		if ( Ambush )
		{
			if ( !Senses.IsValid() ) return null;
			if ( !Senses.FindBestTarget().IsValid() )
			{
				if ( !originalView.HasValue && Senses.Disturbance is { } noise && noise.Source.IsValid() && GetDisposition( noise.Source ) == Disposition.Hostile )
				{
					originalView = Senses.FieldOfView;
					Senses.FieldOfView = 360;
				}
				return null;
			}
			Wake();
		}
		var schedule = base.SelectSchedule();
		var enemy = (schedule as CombatEngageSchedule)?.Target;
		if ( enemy.IsValid() && enemy != lastEnemy ) PlayAlert();
		lastEnemy = enemy;
		return schedule;
	}

	protected override void OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( Ambush && hit.AcceptedDamage > 0 ) Wake();
		base.OnDamaged( hit );
		if ( Health <= 0 || hit.AcceptedDamage <= 0 || Game.Random.Int( 0, 255 ) >= PainChance ) return;
		PainUntil = PainTics / 35f;
		OnPain();
		if ( PainSound is not null ) MapAudio.Play( PainSound, WorldPosition );
	}

	private void Wake()
	{
		Ambush = false;
		if ( originalView is float view && Senses.IsValid() ) Senses.FieldOfView = view;
		originalView = null;
	}

	protected virtual void DropItem() { }
	[Property] public SoundEvent DeathSound { get; set; }

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		Weapon = null;
		base.OnDeath( death );
		if ( DeathSound is not null ) MapAudio.Play( DeathSound, WorldPosition );
		DropItem();
	}

	[Property] public string RaisePrefab { get; set; }
	protected virtual float CorpseLifetime => 0;

	protected override GameObject CreateRagdoll()
	{
		if ( GetComponent<SpriteRenderer>() is not { } live ) return null;
		var corpse = new GameObject( true, $"{DisplayName} corpse" ) { WorldTransform = WorldTransform };
		var sprite = corpse.AddComponent<SpriteRenderer>();
		sprite.Sprite = live.Sprite;
		sprite.Size = live.Size;
		SectorTint.Copy( live, sprite );
		sprite.TextureFilter = live.TextureFilter;
		sprite.Billboard = live.Billboard;
		sprite.Opaque = live.Opaque;
		sprite.IsSorted = live.IsSorted;
		sprite.Shadows = live.Shadows;
		sprite.Lighting = live.Lighting;
		sprite.PlayAnimation( SpriteLoader.DeathAnimation );
		if ( CorpseLifetime > 0 ) corpse.AddComponent<TemporaryEffect>().DestroyAfterSeconds = CorpseLifetime;
		if ( GetComponent<BoxCollider>() is { } hull )
		{
			corpse.Tags.Add( "nocollide_props" );
			var box = corpse.AddComponent<BoxCollider>();
			box.Scale = hull.Scale.WithZ( 2 );
			box.Center = hull.Center.WithZ( Hull( hull ).Mins.z + 1 );
			box.ColliderFlags |= ColliderFlags.IgnoreTraces;
			var body = corpse.AddComponent<Rigidbody>();
			body.Locking = new() { Pitch = true, Yaw = true, Roll = true };
			if ( GetComponent<Rigidbody>() is { } liveBody ) body.Velocity = liveBody.Velocity;
		}
		if ( RaisePrefab is not null && sprite.Sprite?.GetAnimation( SpriteLoader.DeathAnimation ) is { FrameRate: > 0 } death )
		{
			var remains = corpse.AddComponent<Corpse>();
			remains.PrefabPath = RaisePrefab;
			remains.ParentObject = GameObject.Parent;
			remains.BossFloor = (this as FloorBoss)?.BossFloor;
			remains.Ready = (death.Frames.Count - 1) / death.FrameRate;
		}
		if ( Networking.IsActive ) corpse.NetworkSpawn();
		return corpse;
	}
}

public abstract class MonsterAttack : BaseCombatWeapon
{
	public override Transform GetMuzzleTransform() => Holder is BaseNpc npc
		? new Transform( npc.EyePosition, npc.WorldRotation ) : WorldTransform;

	internal void Fire()
	{
		var aim = AimRay;
		var facing = PartialInvisibility.Scatter( (Holder as Monster)?.Enemy, aim.Forward, 360f / 2048 );
		var effects = new ShotEffect[Ballistics.Pellets];
		for ( int i = 0; i < effects.Length; i++ )
		{
			var yaw = (Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 )) * (360f / 4096);
			var hit = BulletTrace( new Ray( aim.Position, Rotation.FromYaw( yaw ) * facing ), Ballistics.Range, 0 ).Run();
			ShootBullet( hit, Game.Random.Int( 1, 5 ) * 3, 0 );
			effects[i] = new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, NoEvents: i > 0 );
		}
		ShootEffects( effects );
	}
}

public abstract class CannonAttack : MonsterAttack
{
	[Property] public string ProjectilePath { get; set; }
	[Property] public float MuzzleHeight { get; set; }

	public override Transform GetMuzzleTransform() => Holder is Monster monster
		? new Transform( monster.WorldPosition + Vector3.Up * MuzzleHeight, monster.WorldRotation )
		: base.GetMuzzleTransform();
}
