namespace Quake.Mods.Rogue;

[Hide]
public sealed class TimeMachine : Component, Component.IDamageable
{
	[Property] public SkinnedModelRenderer Rotor { get; set; }
	[Property] public GameObject Core { get; set; }
	[Property] public LevelTransition Transition { get; set; }
	[Property] public Finale Finale { get; set; }
	[Property] public float MapFloor { get; set; }
	[Property] public Color32[] LavaColors { get; set; }
	[Property] public Model Chunk { get; set; }
	[Property] public string BlastSprite { get; set; }
	[Property] public string BlastSound { get; set; }
	[Property] public Doo OnExplosion { get; set; }
	[Property] public Doo OnCrash { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = 1600;
	public float MaxHealth => 1600;
	[Sync( SyncFlags.FromHost ), Change( nameof( ApplyDamagePose ) )] private int Pose { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnFallingChanged ) )] private bool Falling { get; set; }
	private TimeUntil pain, nextExplosion;
	private TimeSince fallTime;
	private Vector3 fallOrigin;
	private bool splashed;

	protected override void OnStart() => ApplyDamagePose( 0, Pose );

	private void OnFallingChanged( bool previous, bool falling )
	{
		if ( Rotor.IsValid() && Rotor.GetComponent<SpinningOrb>() is { } spin ) spin.Enabled = !falling;
	}

	private void ApplyDamagePose( int old, int pose )
	{
		if ( !Rotor.IsValid() || pose == 0 ) return;
		if ( old > 0 ) Rotor.Morphs.Set( AliasModel.Channel( old ), 0, 0 );
		Rotor.Morphs.Set( AliasModel.Channel( pose ), 1, 0 );
		Rotor.MaterialGroup = $"Skin {pose}";
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Falling || hit.Damage <= 0 ) return;
		if ( Finale.IsValid() && Finale.Running )
		{
			if ( Finale.FiredByRanger( hit.Attacker ) ) Crash( hit.Attacker );
			return;
		}
		Health -= DamageRules.FromAttacker( hit.Damage, hit.Attacker );
		if ( Health > 1100 && pain > 0 ) return;
		if ( Game.Random.Float() < 0.4f )
		{
			pain = 2;
			var offset = Game.Random.Int( 0, 2 ) switch
			{
				0 => new Vector3( 80, 0, -64 ),
				1 => new Vector3( 0, -80, -24 ),
				_ => new Vector3( 64, 48, -48 )
			};
			Explode( WorldPosition + Rotation.FromYaw( Time.Now * 60 ) * offset, hit.Attacker );
		}
		if ( Health < 1000 && !(Finale.IsValid() && Finale.Begin( this )) ) Crash( hit.Attacker );
	}

	private async void Explode( Vector3 position, GameObject attacker )
	{
		await GameTask.DelaySeconds( Game.Random.Float( 0.2f, 0.5f ) );
		if ( !this.IsValid() || GameObject.IsDestroyed ) return;
		RunDoo( OnExplosion, c => c.SetArgument( "user", attacker ) );
		if ( Health < 1250 && Pose == 1 ) Pose = 2;
		else if ( Health < 1500 && Pose == 0 )
		{
			Pose = 1;
			ThrowChunk( WorldPosition + Rotation.FromYaw( Time.Now * 60 ) * new Vector3( 84, 0, -136 ) );
		}
		Burst( position );
		await GameTask.DelaySeconds( 0.7f );
		if ( this.IsValid() && !GameObject.IsDestroyed ) RunDoo( OnExplosion, c => c.SetArgument( "user", attacker ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ThrowChunk( Vector3 position )
	{
		if ( Application.IsHeadless || Chunk is not { IsError: false } ) return;
		var go = new GameObject( true, "Machine debris" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		go.Tags.Add( "debris", "nocollide_props" );
		go.AddComponent<ModelRenderer>().Model = Chunk;
		go.AddComponent<BoxCollider>().Scale = Vector3.One;
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = Vector3.Down * 50;
		body.AngularVelocity = Vector3.One * (300 * System.MathF.PI / 180);
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 5;
	}

	private void Burst( Vector3 position )
	{
		if ( BlastSprite is not null ) Blast.Show( BlastSprite, position );
		if ( BlastSound is not null ) MapAudio.Play( BlastSound, position );
	}

	internal void Crash( GameObject attacker )
	{
		if ( Falling ) return;
		Falling = true;
		fallTime = 0;
		fallOrigin = WorldPosition;
		if ( GetComponent<BoxCollider>() is { } collider )
		{
			collider.Enabled = false;
			if ( Network.Active ) Network.Refresh( collider );
		}
		if ( Core.IsValid() )
		{
			Burst( Core.WorldPosition );
			Core.Destroy();
		}
		if ( GetComponentInParent<MapInstance>() is { } map )
			foreach ( var trail in map.GetComponentsInChildren<LightningTrail>().Where( t => t.Kind == LightningTrail.NodeType.Start ).ToArray() )
				trail.GameObject.Destroy();
		if ( Transition.IsValid() ) Transition.FinishEpisode();
		RunDoo( OnCrash, c => c.SetArgument( "user", attacker ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Falling ) return;
		float t = fallTime;
		WorldPosition = fallOrigin + Vector3.Down * (50 * t + 25 * t * t);
		WorldRotation = Rotation.From( new Angles( 15, 0, 5 ) * t );
		if ( !splashed && WorldPosition.z < -20 )
		{
			splashed = true;
			Splash.Lava( WorldPosition + Vector3.Down * 80, LavaColors );
		}
		else if ( !splashed && nextExplosion <= 0 )
		{
			nextExplosion = 0.1f;
			if ( Game.Random.Float() < 0.3f && BlastSprite is not null ) Blast.Show( BlastSprite, WorldPosition );
		}
		if ( WorldPosition.z < MapFloor - 144 ) GameObject.Destroy();
	}
}
