using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.OpposingForce;

[Title( "Shock Trooper" ), Category( "Opposing Force" )]
[NpcDefinition( "monster_shocktrooper", "strooper", MonsterClass.AlienMilitary, 125, 24, 72, 259, Mount = "opfor",
	Attack = NpcAttack.Projectile, Range = 2048, Gibs = GibSet.Alien, Blood = BloodColor.Yellow )]
public sealed class ShockTrooper : Npc
{
	private const int ChargeCapacity = 8;
	private const string RoachPrefab = "mount://opfor/entities/npcs/monster_shockroach.prefab";
	private static readonly string[] CombatActions = ["frontkick", "standing_mp5", "throwgrenade"];
	private TimeUntil _recharge, _nextShot, _nextSpore;
	private GameObject _shotTarget;
	private Vector3 _toss;

	[Sync( SyncFlags.FromHost )] public int Charge { get; private set; } = ChargeCapacity;

	internal override NpcSounds Sounds { get; } = new( Pain: "shocktrooper/shock_trooper_pain", Death: "shocktrooper/shock_trooper_die",
		Attack: "shocktrooper/shock_trooper_attack.wav" );
	internal override float ViewDot => 0.2f;
	internal override string[] ExtraActions => CombatActions;
	private Vector3 ThrowOrigin => WorldPosition + Vector3.Up * 98;

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = loader.EyePosition.z;

	protected override Relationship GetFallbackRelationship( GameObject other ) =>
		other.GetComponent<Npc>() switch
		{
			AlienGrunt or Gargantua => new( Disposition.Hostile, 3 ),
			{ Classification: MonsterClass.AlienWeapon } => new( Disposition.Hostile ),
			_ => base.GetFallbackRelationship( other )
		};

	protected override void OnStart()
	{
		_recharge = _nextSpore = 1;
		_nextShot = 0.175f;
		base.OnStart();
	}

	protected override void Think()
	{
		if ( Charge < ChargeCapacity && _recharge <= 0 )
		{
			Charge++;
			_recharge = 1;
		}
		base.Think();
	}

	internal override void Engage( GameObject target )
	{
		var offset = target.WorldPosition - WorldPosition;
		var dot = WorldRotation.Forward.Dot( offset.Normal );
		if ( offset.LengthSquared <= 64 * 64 && dot >= 0.7f &&
			ClassOf( target ) is not (MonsterClass.AlienWeapon or MonsterClass.PlayerWeapon) && Find( "frontkick" ) is { } kick )
		{
			Movement?.Stop();
			PlayAction( kick );
			return;
		}
		if ( Charge > 0 )
		{
			base.Engage( target );
			return;
		}
		if ( !TryThrowSpore( target ) ) Movement?.Stop();
	}

	internal override void BeginAttack( GameObject target )
	{
		if ( _nextShot > 0 || Charge <= 0 || target.GetComponent<PlayerController>() is null &&
			target.WorldPosition.DistanceSquared( WorldPosition ) <= 64 * 64 ) return;
		if ( WorldRotation.Forward.Dot( (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal ) < 0.5f ||
			Find( "standing_mp5" ) is not { } shot ) return;
		_shotTarget = target;
		SetAimBlend( shot, AimAt( target ) - AimOrigin );
		PlayAction( shot );
	}

	internal override bool TryOccludedAttack( GameObject target ) => TryThrowSpore( target );

	private bool TryThrowSpore( GameObject target )
	{
		if ( _nextSpore > 0 || Find( "throwgrenade" ) is not { } action ) return false;
		_nextSpore = 1;
		var end = target.WorldPosition + Vector3.Up * 4;
		var distance = ThrowOrigin.Distance( end );
		if ( distance < 256 || Scene.GetAllComponents<ShockTrooper>().Any( trooper => trooper.Health > 0 &&
			trooper.WorldPosition.DistanceSquared( end ) < 256 * 256 ) ) return false;
		if ( !TimedGrenade.TryAim( this, ThrowOrigin, target, end, out _toss, distance / 600, false ) ) return false;
		Movement?.Stop();
		PlayAction( action );
		return true;
	}

	internal override void HandleActionEvent( int id )
	{
		switch ( id )
		{
			case 3:
				var victim = TraceMelee( 70, 10, "club", out _ );
				var push = WorldRotation.Forward * 100 + Vector3.Up * 50;
				if ( victim?.GameObject.GetComponent<PlayerController>() is { } player ) PunchPlayer( player, push, new Angles( 15, 0, 0 ) );
				else PushVictim( victim, push );
				break;
			case 4:
				Shoot();
				break;
			case 7 when !_toss.IsNearlyZero():
				SporeProjectile.ThrowFromNpc( GameObject, ThrowOrigin, _toss );
				_toss = Vector3.Zero;
				_nextSpore = 6;
				break;
		}
	}

	private void Shoot()
	{
		if ( Charge <= 0 || !IsLiveTarget( _shotTarget ) ) return;
		var point = AimAt( _shotTarget );
		if ( !CanHit( _shotTarget, point ) ) return;
		var origin = AttackOrigin;
		ShockBolt.Launch( GameObject, origin, (point - origin).Normal );
		PlayAttackSound( origin );
		Charge--;
		_nextShot = 0.175f;
	}

	internal override NpcCorpse AddCorpseComponent( GameObject go ) => go.AddComponent<DeadShockTrooper>();

	internal override void OnGibbed() => DropRoach( Renderer, WorldPosition, gibbed: true );

	protected override GameObject SpawnPhysicsCorpse()
	{
		if ( DropRoach( Renderer, WorldPosition ) ) Renderer.SetBodyGroup( "weapons", 1 );
		return base.SpawnPhysicsCorpse();
	}

	internal static bool DropRoach( SkinnedModelRenderer renderer, Vector3 feet, bool gibbed = false )
	{
		if ( !Networking.IsHost || !renderer.IsValid() || !renderer.Model.IsValid() || renderer.GetBodyGroup( "weapons" ) == 1 ) return false;
		if ( GameObject.GetPrefab( RoachPrefab ) is not { IsValid: true } prefab ) return false;
		var grip = renderer.GetAttachment( "attachment1" ) ?? renderer.WorldTransform;
		var position = feet + Vector3.Up * (gibbed ? 32 : 48);
		var roach = prefab.Clone( new Transform( position, Rotation.FromYaw( grip.Rotation.Angles().yaw ) ), startEnabled: false ).GetComponent<ShockRoach>( true );
		roach.GameObject.NetworkSpawn( true, null );
		var spread = gibbed ? 100 : 20;
		var lift = gibbed ? Game.Random.Float( 200, 300 ) : Game.Random.Float( 20, 30 );
		roach.Launch( new Vector3( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), lift ) );
		return true;
	}
}
