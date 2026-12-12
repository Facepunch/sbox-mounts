namespace GoldSrc.HalfLife;

[Title( "Nihilanth" ), Category( "Half-Life" )]
[Alias( "GoldSrc.HalfLifeNihilanth" )]
[NpcDefinition( "monster_nihilanth", "nihilanth", MonsterClass.AlienMilitary, 800, 32, 64, 80, HardHealth = 1000, Attack = NpcAttack.Projectile, Damage = 30, Range = 4096, Movement = NpcMovement.Flying, IdleSequence = "float", Blood = BloodColor.Yellow )]
public sealed partial class Nihilanth : Npc
{
	internal override float ViewDot => -1;
	internal override float SightRange => 4096;

	const int SphereCount = 20;
	[Sync( SyncFlags.FromHost )] public int ActiveSpheres { get; private set; } = SphereCount;
	internal override NpcSounds Sounds { get; } = new( Death: "x/x_die1.wav" );
	static readonly string[] Clips = ["float_open", "attack1", "attack1_open", "attack2", "walk_r", "walk_l", "walk_u", "walk_d", "recharge"];
	internal override string[] ExtraActions => Clips;
	// The original encounter checks recharger levels 1 through 9 on successive activities.
	[Sync( SyncFlags.FromHost )] int ExhaustedRechargers { get; set; }
	bool BrainExposed => ExhaustedRechargers >= 9;
	internal override void FinishAction( string name ) => CheckRecharger();
	internal override void FinishMovementCycle() => CheckRecharger();

	Maps.MapEntity _recharger;
	bool _drawingPower;

	internal sealed record SavedPower( int Spheres, int Exhausted, int TeleportStage, string Recharger, bool DrawingPower );

	internal override SavedState CaptureState()
	{
		var state = base.CaptureState();
		state.Power = new( ActiveSpheres, ExhaustedRechargers, _teleportStage,
			_recharger.IsValid() ? _recharger.TargetName : null, _drawingPower );
		return state;
	}

	internal override void RestoreState( SavedState saved, Maps.MapState map, PlayerController player )
	{
		base.RestoreState( saved, map, player );
		if ( saved.Power is not {} power ) return;
		ActiveSpheres = power.Spheres;
		ExhaustedRechargers = power.Exhausted;
		_teleportStage = power.TeleportStage;
		_recharger = power.Recharger is null ? null : map.Find( power.Recharger );
		_drawingPower = _recharger.IsValid() && power.DrawingPower;
	}

	void CheckRecharger()
	{
		if ( BrainExposed || _recharger.IsValid() || (Health >= MaxHealth / 2 && ActiveSpheres >= SphereCount / 2) ) return;
		var map = GetComponent<Maps.Monster>()?.Map;
		if ( map.IsValid() )
		{
			var closest = 8192f * 8192f;
			foreach ( var crystal in map.FindAll( $"n_recharger{ExhaustedRechargers + 1}" ) )
			{
				var distance = (crystal.WorldPosition - WorldPosition).LengthSquared;
				if ( distance >= closest ) continue;
				closest = distance;
				_recharger = crystal;
			}
		}
		if ( !_recharger.IsValid() ) ExhaustedRechargers++;
	}

	protected override void Think()
	{
		if ( !_recharger.IsValid() )
		{
			_drawingPower = false;
			base.Think();
			return;
		}
		if ( AdvanceAction() || !_recharger.IsValid() ) return;
		var height = _recharger.WorldPosition.z;
		if ( System.MathF.Abs( height - WorldPosition.z ) >= 128 )
		{
			MoveToward( WorldPosition.WithZ( height - HoverClearance ), 32, faceTarget: _recharger.GameObject );
			return;
		}
		Movement?.Stop();
		if ( Find( "recharge" ) is not { } recharge ) return;
		if ( !_drawingPower )
		{
			foreach ( var target in _recharger.Map.FindAll( $"n_draw{ExhaustedRechargers + 1}" ).ToArray() )
				if ( target.IsValid() ) target.Use( GameObject, GetComponent<Maps.Monster>(), (int)Maps.UseType.On, 1 );
			_drawingPower = true;
		}
		PlayAction( recharge );
	}

	bool IsBrainHit( DamageInfo info ) => BrainExposed && HitStudioModel( info ) && info.Damage > 2 && HitGroups( info ).Has( "hitgroup_2" );

	internal override StudioSequence RestSequence => BrainExposed ? Find( "float_open" ) : base.RestSequence;
	internal override float PlaybackRate => MaxHealth > 0 ? 2 - (Health / MaxHealth).Clamp( 0, 1 ) : 1;
	internal override float HoverClearance => System.MathF.Max( 64, -(Find( "float" )?.Description.Min.z ?? 0) );

	internal override float MovementPlaybackRate( StudioSequence sequence, float speed ) => PlaybackRate;

	internal override StudioSequence MovementSequence( float speed )
	{
		if ( BrainExposed ) return RestSequence;
		var velocity = WorldRotation.Inverse * Animation.MoveVelocity;
		if ( velocity.y < -30 ) return Find( "walk_r" );
		if ( velocity.y > 30 ) return Find( "walk_l" );
		if ( velocity.z > 30 ) return Find( "walk_u" );
		if ( velocity.z < -30 ) return Find( "walk_d" );
		return RestSequence;
	}
	GameObject _enemy;
	int _pairsRemaining;
	TimeSince _volleyAge;
	TimeUntil _nextHeal, _nextPain;

	internal override void OnModelLoaded( ModelLoader loader )
	{
		EyeHeight = 300;
	}

	internal override void PlaceAtSpawn()
	{
		base.PlaceAtSpawn();
		if ( Movement is Sandbox.Npcs.Layers.FlyingLayer flight ) flight.HoverHeight = HoverClearance;
	}

	internal override void BeginAttack( GameObject target )
	{
		_enemy = target;
		var sequence = BrainExposed && Health < MaxHealth / 2 ? "attack1_open" : Game.Random.Int( 0, 1 ) == 1 && FindTeleport( out _, out _ ) ? "attack2" : "attack1";
		if ( Find( sequence ) is { } attack ) PlayAction( attack );
	}

	internal override void HandleActionEvent( int id )
	{
		if ( id == 4 )
		{
			if ( _recharger.IsValid() && ActiveSpheres < SphereCount ) ActiveSpheres++;
			else _recharger = null;
			return;
		}
		if ( id == 5 )
		{
			EmitSound( "x/x_recharge", WorldPosition, attenuation: 0.2f );
			return;
		}
		if ( !IsLiveTarget( _enemy ) ) return;
		if ( id == 6 )
		{
			FireFromHand( 3, Vector3.Zero );
			return;
		}
		if ( id == 3 && FindTeleport( out var leaving, out var touch ) )
		{
			FireTeleport( _enemy, leaving, touch );
			return;
		}
		if ( id != 2 && id != 3 ) return;
		if ( Game.Random.Int( 0, 4 ) == 0 ) EmitSound( "x/x_attack", WorldPosition, attenuation: 0.2f );
		EmitSound( "x/x_ballattack1.wav", WorldPosition, attenuation: 0.2f );
		HandLight( 3 );
		HandLight( 4 );
		_pairsRemaining = 5;
		_volleyAge = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 || !Renderer.IsValid() || !Renderer.Animation.IsValid ) return;
		if ( Networking.IsHost )
		{
			if ( Health < MaxHealth && ActiveSpheres > 0 && _nextHeal <= 0 )
			{
				ActiveSpheres--;
				Health = System.MathF.Min( MaxHealth, Health + MaxHealth / SphereCount );
				_nextHeal = 0.1f;
			}
			UpdateVolley();
		}
		if ( !Application.IsDedicatedServer ) UpdateSpheres();
	}

	void UpdateVolley()
	{
		if ( _pairsRemaining == 0 ) return;
		float age = _volleyAge;
		if ( age >= 1 || !IsLiveTarget( _enemy ) )
		{
			_pairsRemaining = 0;
			return;
		}

		while ( _pairsRemaining > 0 )
		{
			float late = age - (5 - _pairsRemaining) * 0.2f;
			if ( late < 0 ) break;
			var aim = (_enemy.WorldPosition - WorldPosition).Normal;
			var offset = (aim - GetVelocity( GameObject )) * late;
			FireFromHand( 3, offset );
			FireFromHand( 4, offset );
			_pairsRemaining--;
		}
	}

	void FireFromHand( int index, Vector3 offset )
	{
		if ( Renderer.GetAttachment( $"attachment{index}" ) is not { } hand ) return;
		var origin = hand.Position + offset;
		var direction = (_enemy.WorldPosition - origin).Normal;
		NpcProjectile.Fire<NihilanthZap>( GameObject, ProjectilePath, Definition.Damage, _enemy, origin, direction, null );
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		if ( damage.Instigator == GameObject )
		{
			damage.AcceptedDamage = 0;
			return;
		}
		if ( !IsBrainHit( damage.DamageInfo ) ) damage.AcceptedDamage = System.MathF.Min( damage.AcceptedDamage, System.MathF.Max( 0, Health - 1 ) );
	}

	internal override void ShowWound( Component.IDamageable.DamageEvent hit )
	{
		var info = hit.DamageInfo;
		if ( !HitStudioModel( info ) || hit.Instigator == GameObject || Health <= 0 ) return;
		if ( IsBrainHit( info ) ) return;
		BloodEffects.Stream( (int)Definition.Blood, info.Position, (info.Position - WorldPosition).Normal,
			info.Damage + 100 * (1 - (Health + hit.AcceptedDamage) / MaxHealth) );
	}

	internal override void ConfigureMapEntity( Bsp.Entity entity )
	{
		var monster = GetComponent<Maps.Monster>( true );
		if ( !monster.IsValid() || !monster.Map.IsValid() ) return;
		monster.UseMethods[(int)Maps.UseType.Off] = null;
		var input = new GameObject( GameObject, true, "Nihilanth ending" ).AddComponent<NihilanthEnding>();
		input.Map = monster.Map;
		input.TargetName = entity.TargetName;
		input.UseMethods = [nameof( Maps.MapEntity.TurnOff ), null, null, null];
		input.KillInput = null;
		input.Map.Entities.Add( input );
	}

	internal override NpcCorpse AddCorpseComponent( GameObject go )
	{
		var corpse = go.AddComponent<DyingNihilanth>();
		var input = GetComponentInChildren<NihilanthEnding>();
		if ( input.IsValid() )
		{
			go.SetParent( input.Map.GameObject, true );
			input.GameObject.SetParent( go, false );
			input.Enemy = _enemy;
			corpse.Ending = input;
		}
		return corpse;
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		if ( Health <= 0 || _nextPain > 0 ) return;
		if ( Health > MaxHealth / 2 )
			EmitSound( "x/x_laugh", WorldPosition, attenuation: 0.2f );
		else if ( BrainExposed )
			EmitSound( $"x/x_pain{Game.Random.Int( 1, 2 )}.wav", WorldPosition, attenuation: 0.2f );
		_nextPain = Game.Random.Float( 2, 5 );
	}

	internal override void DeathSound() => EmitSound( Sounds.Death, WorldPosition, attenuation: 0.1f );

	protected override GameObject CreateCorpse() => Find( "die1" ) is { } death ? NpcCorpse.Spawn( this, death, true ) : base.CreateCorpse();
}
