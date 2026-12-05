using GoldSrc.HalfLife;
using System;

namespace GoldSrc.CryOfFear;

[Title( "Book Simon" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_booksimon", "booksimon", MonsterClass.AlienMonster, 300, 4, 72, 34.4f,
	Mount = "cof", Attack = NpcAttack.Bullet, Range = 1024, Blood = Npc.BloodColor.Red, IdleSequence = "idle_shotgun" )]
public sealed class BookSimon : Npc
{
	public enum Weapon { Shotgun, Glock, Tmp }
	enum Phase { Hidden, Appearing, Firing, Leaving }

	const int PhaseHealth = 60;
	const string AimYawParameter = "booksimon_aim_yaw";
	const string TmpLoop = "weapons/tmp/tmp_shoot_loop.wav";
	const string TmpEnd = "weapons/tmp/tmp_shoot_end.wav";
	static readonly string[] Controls = [null, null, AimYawParameter];

	[Property, Hide] public bool Phased { get; set; }
	[Property, Hide] public Weapon Firearm { get; set; }
	[Property, Hide] public int RetreatDistance { get; set; } = 50;
	[Property, Hide] public string HealthTarget { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( PhaseChanged ) )] int StateValue { get; set; }
	Phase State
	{
		get => (Phase)StateValue;
		set => StateValue = (int)value;
	}
	[Sync( SyncFlags.FromHost )] bool TmpFiring { get; set; }
	[Sync( SyncFlags.FromHost )] float AimYaw { get; set; }

	StudioController _aimController;
	GameObject _encounterTarget;
	TimeUntil _nextShot;
	int _rounds;
	int _damageTaken;
	SoundHandle _tmp;
	SoundFile _tmpSample;

	string WeaponSequence => Firearm switch
	{
		Weapon.Glock => "glock",
		Weapon.Tmp => "tmp",
		_ => "shotgun"
	};

	int MuzzleIndex => Firearm switch
	{
		Weapon.Glock => 1,
		Weapon.Tmp => 3,
		_ => 2
	};

	internal override int EffectiveBody => Firearm switch
	{
		Weapon.Glock => 3,
		Weapon.Tmp => 7,
		_ => 1
	};

	internal override StudioSequence RestSequence => Phased ? Find( $"{WeaponSequence}_idle" ) : base.RestSequence;
	internal override string[] ExtraActions => Phased ? [$"{WeaponSequence}_appear", $"{WeaponSequence}_idle", $"{WeaponSequence}_disappear"] : [];
	internal override string[] ControllerParameters => Controls;
	internal override Vector3 AttackOrigin => Renderer?.GetAttachment( $"attachment{MuzzleIndex}" )?.Position ?? EyePosition;

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		Phased = entity.GetFloat( "frags" ) != 0;
		if ( !Phased ) return;

		Firearm = entity.GetInt( "iuser4" ) switch
		{
			1 => Weapon.Glock,
			2 => Weapon.Tmp,
			_ => Weapon.Shotgun
		};
		HealthTarget = entity.GetString( "message" );
		var distance = entity.GetInt( "iuser2" );
		RetreatDistance = distance != 0 ? distance : 50;
		Health = PhaseHealth;
		HoldMapPosition();
		UpdateVisibility();
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		EyeHeight = 28;
		_aimController = loader.Controllers.FirstOrDefault();
		UpdateVisibility();
	}

	void PhaseChanged( int previous, int current ) => UpdateVisibility();

	void UpdateVisibility()
	{
		var visible = !Phased || State != Phase.Hidden;
		if ( Renderer.IsValid() ) Renderer.Enabled = visible;
		if ( GetComponentInChildren<ModelHitboxes>( true ) is { } hitboxes ) hitboxes.Enabled = visible;
		if ( GetComponentInChildren<BoxCollider>( true ) is { } hull ) hull.Enabled = visible;
	}

	internal void Activate( GameObject activator )
	{
		if ( !Networking.IsHost || !Phased || State != Phase.Hidden || !activator.IsValid() ) return;
		_encounterTarget = activator;
		_rounds = Firearm switch { Weapon.Shotgun => 5, Weapon.Glock => 15, _ => 30 };
		State = Phase.Appearing;
	}

	protected override void Think()
	{
		if ( RestSequence is null || IsScripted ) return;
		if ( !Phased )
		{
			base.Think();
			if ( _nextShot <= 0 && FindVisibleEnemy() is { } target && IsLiveTarget( target ) && CanHit( target, AimAt( target ) ) )
				Shoot( target );
			return;
		}

		if ( State == Phase.Hidden ) return;
		if ( IsLiveTarget( _encounterTarget ) )
			AimYaw = (WorldRotation.Inverse * (_encounterTarget.WorldPosition - WorldPosition)).EulerAngles.Normal.yaw;
		if ( AdvanceAction() ) return;
		if ( State == Phase.Appearing )
		{
			PlayAction( Find( $"{WeaponSequence}_appear" ) );
			return;
		}
		if ( State != Phase.Firing ) return;

		if ( !IsLiveTarget( _encounterTarget ) )
			_encounterTarget = Scene.GetAllComponents<PlayerController>().Select( player => player.GameObject ).FirstOrDefault( IsLiveTarget );
		if ( _rounds <= 0 || _damageTaken >= PhaseHealth ||
			(_encounterTarget.IsValid() && WorldPosition.Distance( _encounterTarget.WorldPosition ) <= RetreatDistance) )
		{
			StopTmp();
			State = Phase.Leaving;
			PlayAction( Find( $"{WeaponSequence}_disappear" ) );
			return;
		}

		if ( !_encounterTarget.IsValid() || !CanHit( _encounterTarget, AimAt( _encounterTarget ) ) )
		{
			StopTmp();
			return;
		}
		if ( _nextShot <= 0 )
		{
			_rounds--;
			Shoot( _encounterTarget );
		}
	}

	// The ordinary actor's shotgun cadence is handled by Think, independently of its walk cycle.
	internal override void BeginAttack( GameObject target ) { }
	internal override StudioSequence SelectFlinch( Component.IDamageable.DamageEvent damage ) =>
		Phased ? null : base.SelectFlinch( damage );
	protected override GameObject CreateCorpse() => null;

	internal override void FinishAction( string name )
	{
		if ( State == Phase.Appearing && name == $"{WeaponSequence}_appear" ) State = Phase.Firing;
		else if ( State == Phase.Leaving && name == $"{WeaponSequence}_disappear" ) GameObject.Destroy();
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		if ( Phased && (State is Phase.Hidden or Phase.Leaving || _damageTaken >= PhaseHealth) )
		{
			hit.Cancelled = true;
			return;
		}

		base.ModifyDamage( hit );
		BookSimonHealth.ScaleBulletHit( hit );
		if ( !Phased ) return;

		// Each apparition spends its own 60 points, then leaves. Only the shared map actor can die.
		var amount = hit.AcceptedDamage;
		if ( !float.IsFinite( amount ) || amount <= 0 ) return;
		hit.AcceptedDamage = 0;
		_damageTaken = (int)Math.Min( PhaseHealth, _damageTaken + amount );
		Health = Math.Max( 1, PhaseHealth - _damageTaken );
		BookSimonHealth.FindFor( this, HealthTarget )?.ApplyDamage( amount, false, hit.Instigator );
	}

	void Shoot( GameObject target )
	{
		var origin = AttackOrigin;
		var aim = AimAt( target );
		switch ( Firearm )
		{
			case Weapon.Glock:
				PlayGunshot( "weapons/glock/glock_fire.wav", origin );
				TraceBullets( origin, aim, 5, 1, 0.0349f, AttackRange, tracerFrequency: 4 );
				_nextShot = 0.6f + Game.Random.Float( 0, 0.5f );
				break;
			case Weapon.Tmp:
				TmpFiring = true;
				EmitStimulus( Sandbox.Npcs.StimulusKinds.Gunshot, radius: 384, lifetime: 0.3f );
				TraceBullets( origin, aim, 1, 1, 0.08716f, AttackRange, tracerFrequency: 1 );
				_nextShot = 0.09f;
				break;
			default:
				PlayGunshot( "weapons/shotgun/shoot.wav", origin );
				TraceBullets( origin, aim, 5, Phased ? 2 : 1, 0.04362f, AttackRange, tracerFrequency: 10 );
				_nextShot = 1 + Game.Random.Float( 0, 0.5f );
				break;
		}
		MuzzleFlash( origin, "muzzleflash", Firearm == Weapon.Glock ? 10 : 24, "cof" );
	}

	void StopTmp()
	{
		if ( !TmpFiring ) return;
		TmpFiring = false;
		EmitSound( TmpEnd, AttackOrigin );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _aimController is not null && Renderer?.Animation.IsValid == true )
			Renderer.Animation.Parameters.TrySet( AimYawParameter, _aimController.Fraction( AimYaw ) );
		if ( !TmpFiring || Health <= 0 )
		{
			if ( _tmp.IsValid() ) _tmp.Stop();
			_tmp = null;
			return;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( _tmpSample is null && Sandbox.Mounting.Directory.Get( "cof" ) is GameMount mount && mount.NpcAudio.Find( TmpLoop ) is { } path )
			_tmpSample = SoundFile.Load( path );
		if ( _tmpSample is null ) return;
		if ( !_tmp.IsValid() || !_tmp.IsPlaying ) _tmp = GoldSrcSoundEvents.Play( _tmpSample, AttackOrigin );
		if ( _tmp.IsValid() ) _tmp.Position = AttackOrigin;
	}

	protected override void OnDisabled()
	{
		_tmp?.Stop();
		_tmp = null;
		base.OnDisabled();
	}
}
