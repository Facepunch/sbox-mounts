using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class Outrider
{
	[Sync( SyncFlags.FromHost )] public int Missiles { get; private set; } = 5;
	public int Pairs { get; private set; }
	public int Hits { get; private set; }
	[Sync( SyncFlags.FromHost )] public int HitKind { get; private set; }
	[Sync( SyncFlags.FromHost )] public int HitPercent { get; private set; }
	[Sync( SyncFlags.FromHost )] public int HitAlpha { get; private set; }

	internal void SetHitDisplay( int kind, int percent, int alpha )
	{
		if ( alpha != 0 )
		{
			if ( kind != HitKind ) HitKind = kind;
			if ( percent != HitPercent ) HitPercent = percent;
		}
		if ( alpha != HitAlpha ) HitAlpha = alpha;
	}
	float dying;
	int primary, secondary;
	[Sync( SyncFlags.FromHost )] public int RefillTicks { get; private set; }
	float turretDelay;
	int turretClock;
	int phase, flightPair;
	struct Shot
	{
		internal ModelRenderer Model;
		internal Component Target;
		internal PlayerController Shooter;
		internal float Life, Speed, Damage;
		internal int Type;
		internal Vector3 Direction;
	}
	// Sandbox combines both stations in DATA30's 50-slot Blst budget.
	// A full second of co-op fire can have at most 26 turret and 8 flight bolts in transit.
	const int BoltSlots = 50, TotalSlots = BoltSlots+5;
	Shot[] shots;
	// Some targets (including local walker hit zones) have no network identity.
	// Only active DATA30 missile slots are published, once per host update.
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> MissilePoses { get; set; } = new();
	struct Flash { internal ModelRenderer Model; internal float Life; }
	Flash[] flashes;
	int nextFlash;

	static void SoundAt( SoundEvent cue, Vector3 origin )
	{
		if ( cue != null ) Sound.Play( cue,origin ).Pitch = .25f;
	}

	float menuHitTime;
	void Weapons()
	{
		if ( menuHitTime > 0 )
		{
			menuHitTime = Math.Max( 0, menuHitTime - Tick );
			SetHitDisplay( 100, 100, (int)(255 * Math.Min( 1, menuHitTime )) );
		}
		AdvanceShots( Tick );
		if ( primary>0 ) primary--;

		if ( secondary>0 ) secondary--;
		if ( Missiles == 0 && --RefillTicks<=0 )
		{
			Missiles=5;
			SoundAt( beep,WorldPosition );
			SoundAt( beep,WorldPosition );
		}
		bool forward = driver.IsValid() && !Turret && !Landed && !Landing && !lifting;
		bool turret = Turret || operatorSeat.IsValid();
		if ( !controls.Held(PilotKey.X) ) primary=Math.Min(primary,6);
		if ( forward && controls.Held(PilotKey.X) && primary==0 )
		{
			bool upper = flightPair++%2==0;
			// 41B269: PC forward mounts remain independent of the gunner.
			var mid=WorldPosition+WorldRotation.Forward*(10*S)+WorldRotation.Up*((upper?5.6f:-5.6f)*S);
			var side=WorldRotation.Left*S;
			if ( Launch(mid+side,WorldRotation.Forward,3000,0) |
				Launch(mid-side,WorldRotation.Forward,3000,0) ) Pairs++;
			primary=18;
		}
		var rotation=WorldRotation*Aim.ToRotation();
		var origin=WorldPosition+WorldRotation*assets.Top;
		// 4969C0 clamps ordinary PC updates to at least 20 ms. Run that
		// clock at its fastest wall-time rate inside the 60 Hz combat loop.
		if ( (turretClock+=5)>=6 )
		{
			turretClock-=6;
			if ( turretDelay>0 ) turretDelay=(float)(turretDelay-.02);
			else if ( turret && sight.Held(PilotKey.X) )
			{
				// 404C82, 4055F2..405719. Advance even on a blocked pair.
				turretDelay=.05f;
				bool upper=(++phase&1)!=0;
				float dot=rotation.Forward.Dot(WorldRotation.Up);
				if ( (upper?dot:-dot)>=-.1f )
					FireTurret(upper,rotation);
			}
		}
		if ( (forward && forwardMissile) || (turret && turretMissile) )
		{
			bool fromGun = turret && turretMissile;
			var r = fromGun?rotation:WorldRotation;
			if ( Missiles>0 && secondary==0 && Launch( fromGun?origin+r.Forward*70:WorldPosition+r.Forward*150,
				r.Forward,fromGun?410:Math.Max(450,Speed+120),2 ) )
			{
				secondary=60;
				if ( --Missiles==0 ) RefillTicks=900;
			}
			else SoundAt( empty,WorldPosition );
		}
		forwardMissile=turretMissile=false;
	}

	// DATA30 record 539. Centers of the four rim vertices at maximum
	// forward extent for each barrel, in the mounted gun's local space.
	static readonly Vector3 Port = new(115.6096f,7.4039f,7.2723f);
	static readonly Vector3 Starboard = new(115.6096f,-8.7745f,7.2723f);

	void FireTurret( bool upper, Rotation aimRotation )
	{
		var pivot=WorldPosition+WorldRotation*(upper?assets.Top:assets.Bottom);
		var gunRotation=upper?aimRotation:aimRotation*Rotation.FromRoll(180);
		if ( Launch(pivot+gunRotation*Port,aimRotation.Forward,3000,1) |
			Launch(pivot+gunRotation*Starboard,aimRotation.Forward,3000,1) ) Pairs++;
	}

	internal void DefenseShot( Vector3 origin, Vector3 dir, float damage )
	{
		if ( Mission.IsValid() && Networking.IsHost ) Launch( origin, dir, 3000, 3, damage );
	}

	bool Launch( Vector3 pos,Vector3 dir,float speed,int type, float raw = 0 )
	{
		shots ??= new Shot[TotalSlots];
		int end = type == 2 ? TotalSlots : Chase ? 40 : BoltSlots;
		for ( int i=type==2?BoltSlots:0;i<end;i++ )
		{
			if ( shots[i].Life>0 ) continue;
			SpawnShot(i,pos,dir,speed,type,raw);
			return true;
		}
		return false;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void SpawnShot( int i,Vector3 pos,Vector3 dir,float speed,int type,float raw )
	{
		if ( assets?.Hull==null ) return;
		if ( type==2 && !Networking.IsHost )
		{
			SoundAt( missile,pos );
			return;
		}
		shots ??= new Shot[TotalSlots];
		ref var b=ref shots[i];
		bool rocket=type==2;
		if ( !b.Model.IsValid() ) b.Model=Visual( rocket?"Proton missile":"Outrider bolt",rocket?assets.Missile:assets.Beam,default );
		b.Model.GameObject.Parent=null;
		b.Model.Enabled=true;
		b.Model.WorldPosition=pos;
		b.Model.WorldRotation=Rotation.LookAt(dir)*Rotation.FromYaw(-90);
		b.Model.WorldScale=rocket?Vector3.One: new Vector3(1,type is 1 or 3 ? 300 : 200,1);
		b.Direction=dir;
		b.Speed=speed;
		b.Life=rocket?VehicleCombat.MissileLife:type==3?5:1;
		b.Damage = raw;
		b.Target=rocket ? Acquire(pos,dir) : null;
		b.Type=type;
		b.Shooter=type==3 ? null : operatorSeat.IsValid() && (type==1 || rocket && turretMissile) ? operatorSeat : driver;
		if ( rocket || i%2==0 ) SoundAt( rocket?missile:gun,pos );
	}

	// Sandbox guidance uses the nearest visible hostile inside the nose cone.
	Component Acquire( Vector3 pos,Vector3 dir )
	{
		Component best=null;
		float distance=3000*S;
		foreach ( var obj in Scene.GetAllComponents<IDamageable>() )
		{
			if ( obj is not Component actor || !actor.Active || obj.Health<=0 || ImperialTargets.BelongsTo(actor.GameObject,this) ) continue;
			if ( !actor.Tags.Has("npc") && actor is not HothZone && actor is not EchoZone && !actor.GetComponent<PlayerController>().IsValid() ) continue;
			var point=ImperialTargets.Center(actor);
			var d=point-pos;
			if ( d.Length>=distance || d.Normal.Dot(dir)<.94f ) continue;
			var tr=Scene.Trace.Ray(pos,point).IgnoreGameObjectHierarchy(GameObject).Run();
			if ( tr.Hit && !ImperialTargets.BelongsTo(tr.GameObject,actor) ) continue;
			best=actor;
			distance=d.Length;
		}
		return best;
	}

	void AdvanceShots( float dt )
	{
		if ( shots==null ) return;
		for ( int i=0;i<shots.Length;i++ )
		{
			ref var b=ref shots[i];
			if ( b.Life<=0 ) continue;
			var pos=b.Model.WorldPosition;
			if ( b.Target.IsValid() && VehicleCombat.MissileSteering( b.Life ) )
			{
				var want=(ImperialTargets.Center(b.Target)-pos).Normal;
				b.Direction=Vector3.Lerp(b.Direction,want,dt*5).Normal;
				b.Model.WorldRotation=Rotation.LookAt(b.Direction)*Rotation.FromYaw(-90);
			}
			var end=pos+b.Direction*(b.Speed*S*Math.Min(dt,b.Life));
			b.Life-=dt;
			var ray = Scene.Trace.Ray( pos, end );
			if ( b.Type != 3 ) ray = ray.IgnoreGameObjectHierarchy( GameObject );
			var tr = ray.Run();
			if ( Networking.IsHost && b.Type != 3 && Mission.IsValid() &&
				Mission.Impact( pos, end, tr.Hit ? tr.Fraction : 1, b.Type, b.Life, out var at ) )
			{
				b.Life = 0;
				++Hits;
				Detonate( at, b.Type == 2 ? 6 : 1 );
			}
			else if ( tr.Hit && b.Type == 3 )
			{
				b.Life = 0;
				if ( Networking.IsHost && tr.GameObject?.GetComponentInParent<Outrider>() == this )
				{
					Damage( b.Damage * VehicleCombat.OutriderRatio );
					SoundAt( hit, tr.EndPosition );
				}
			}
			else if ( tr.Hit )
			{
				b.Life=0;
				if ( Networking.IsHost )
				{
					if ( Mission.IsValid() ) Mission.WorldHit( tr.GameObject, tr.EndPosition );
					var victim=tr.GameObject?.GetComponentInParent<IDamageable>();
					if ( !Mission.IsValid() && victim is StarDestroyer { Standalone: true } ship && ship.CollisionBody == tr.GameObject )
					{
						menuHitTime = 10;
						SetHitDisplay( 100, 100, 255 );
					}
					if ( victim!=null )
					{
						float amount = VehicleCombat.OutriderHit( b.Type, victim is Outrider );
						victim.OnDamage( new DamageInfo(amount,b.Shooter.IsValid()?b.Shooter.GameObject:GameObject,GameObject){ Position=tr.EndPosition,Origin=pos,Normal=tr.Normal } );
						Hits++;
					}
					Detonate(tr.EndPosition,b.Type==2?6:1);
				}
			}
			if ( b.Life<=0 ){ b.Model.Enabled=false; b.Target=null; b.Shooter=null; }
			else b.Model.WorldPosition=end;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Detonate( Vector3 pos,int size )
	{
		if ( size==18 && !Networking.IsHost ) ClearShots();
		if ( assets?.Explosion==null ) return;
		flashes ??= new Flash[16];
		ref var fx=ref flashes[nextFlash];
		nextFlash=(nextFlash+1)%flashes.Length;
		if ( !fx.Model.IsValid() ) fx.Model=Visual("Outrider impact",assets.Explosion[^1],default);
		fx.Model.GameObject.Parent=null;
		fx.Model.Enabled=true;
		fx.Model.WorldPosition=pos;
		fx.Model.WorldScale=Vector3.One*size;
		fx.Life=assets.Explosion.Length*.05f;
		if ( size==18 ) dying=fx.Life;
		if ( size>1 ) SoundAt(burst,pos);
	}

	void UpdateMissilePoses()
	{
		if ( shots == null && (Networking.IsHost || MissilePoses.Count == 0) ) return;
		shots ??= new Shot[TotalSlots];
		for ( int i = BoltSlots; i < TotalSlots; i++ )
		{
			ref var shot = ref shots[i];
			if ( Networking.IsHost )
			{
				if ( shot.Life > 0 )
				{
					var current = new Transform( shot.Model.WorldPosition, shot.Model.WorldRotation );
					if ( !MissilePoses.TryGetValue( i, out var prior ) || !prior.Equals( current ) ) MissilePoses[i] = current;
				}
				else if ( MissilePoses.ContainsKey( i ) ) MissilePoses.Remove( i );
				continue;
			}

			// Guests never trace or steer these slots, including on a late join.
			if ( Health <= 0 || !MissilePoses.TryGetValue( i, out var pose ) )
			{
				if ( shot.Model.IsValid() ) shot.Model.Enabled = false;
				continue;
			}
			if ( !shot.Model.IsValid() )
			{
				shot.Model = Visual( "Proton missile",assets.Missile,default );
				shot.Model.GameObject.Parent = null;
			}
			shot.Model.WorldPosition = pose.Position;
			shot.Model.WorldRotation = pose.Rotation;
			shot.Model.Enabled = true;
		}
	}

	void AdvanceFx()
	{
		UpdateMissilePoses();
		if ( !Networking.IsHost ) AdvanceShots(Time.Delta);
		// A missing or reloaded local effect must never strand a dead host hull.
		if ( Networking.IsHost && Health<=0 && (dying-=Time.Delta)<=0 )
		{
			GameObject.Destroy();
			return;
		}
		if ( flashes==null ) return;
		for ( int i=0;i<flashes.Length;i++ )
		{
			ref var fx=ref flashes[i];
			if ( fx.Life<=0 ) continue;
			fx.Life-=Time.Delta;
			if ( fx.Life<=0 ) fx.Model.Enabled=false;
			else fx.Model.Model=assets.Explosion[Math.Min(assets.Explosion.Length-1,(int)(fx.Life/.05f))];
		}
	}
	void RenderFx()
	{
		if ( flashes==null || !Scene.Camera.IsValid() ) return;
		foreach ( var fx in flashes )
			if ( fx.Life>0 ) fx.Model.WorldRotation=Rotation.LookAt(Scene.Camera.WorldPosition-fx.Model.WorldPosition)*Rotation.FromYaw(-90);
	}
	void ClearShots()
	{
		if ( menuHitTime > 0 ) { menuHitTime = 0; SetHitDisplay( 0, 0, 0 ); }
		if ( shots!=null ) foreach(var shot in shots) if(shot.Model.IsValid())shot.Model.GameObject.Destroy();
		if ( flashes!=null ) foreach(var fx in flashes) if(fx.Model.IsValid())fx.Model.GameObject.Destroy();
		if ( Networking.IsHost && MissilePoses.Count > 0 ) MissilePoses.Clear();
		shots=null;
		flashes=null;
	}
}
