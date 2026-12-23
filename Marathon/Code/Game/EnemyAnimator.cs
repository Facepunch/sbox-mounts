using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// Moves an enemy's body with Marathon's own clips: it blends walks and runs by direction and speed,
/// lays the game's aim grid and recoil over them, and points the gun at the target. Runs on every
/// client from the few values <see cref="MarathonEnemy"/> shares.
/// </summary>
[Title( "Marathon Enemy Animator" ), Category( "Marathon" )]
public sealed class EnemyAnimator : Component
{
	const float Scale = 39.37f;

	[Property] public string Kind { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>What the gun hand carries; follows the hand bone.</summary>
	[Property] public GameObject Gun { get; set; }

	/// <summary>How the enemy is moving, in world space, in inches a second.</summary>
	public Vector3 Velocity { get; set; }

	/// <summary>What it is aiming at, or null when at ease.</summary>
	public Vector3? AimAt { get; set; }

	/// <summary>What it is looking at without aiming.</summary>
	public Vector3? LookAt { get; set; }

	public bool Airborne { get; set; }

	/// <summary>What a robot's face shows: 0 calm, 1 suspicious, 2 fighting, -1 dead.</summary>
	public int Mood { get; set; }
	int shownMood = int.MinValue;

	/// <summary>Whether a trooper's hard-light shield stands.</summary>
	public bool Shielded { get; set; } = true;

	/// <summary>Flashes the shield red, for a hit on its weak point.</summary>
	public void ShieldStruck() => shield?.Flash();
	EnemyShield shield;

	/// <summary>The whole-body clip playing over everything else, or 0.</summary>
	public uint Action { get; private set; }
	public float ActionTime { get; private set; }

	EnemyKind kind;
	EnemyRig rig;
	EnemyClips clips;
	EnemyRig.Pose pose, other, blend, held;
	Rotation[] rot, localRot;
	Vector3[] pos, localPos;
	BoneCollection.Bone[] bones;
	Gait walk, run, sprint;

	float standing, phase, idleTime, moving, running, sprinting, aiming, fireTime = 99, air, airTime;
	float actionSpeed = 1, actionIn, actionOut;
	bool actionHold;
	Vector2 heading;
	float aimYaw, aimPitch, turnTime = -1;
	uint turnClip;
	float lastYaw, turnRate;

	/// <summary>Four directions of one gait, and how fast each covers ground, measured from its own footfalls.</summary>
	sealed class Gait
	{
		public TigerClip[] Clips;
		public float[] Speeds;
		public float Duration;
	}

	public bool Ready => rig is not null && Renderer.IsValid();
	public float WalkSpeed => walk?.Speeds.FirstOrDefault() ?? 60;
	public float RunSpeed => run?.Speeds.FirstOrDefault() ?? sprint?.Speeds.FirstOrDefault() ?? WalkSpeed;
	public float SprintSpeed => sprint?.Speeds.FirstOrDefault() ?? RunSpeed;

	protected override void OnEnabled() => Load();

	bool Load()
	{
		if ( rig is not null ) return true;
		if ( MarathonMount.Current is not { } mount || EnemyCatalog.Find( Kind ) is not { } found ) return false;
		kind = found;
		clips = kind.Clips;
		rig = mount.EnemyRig( kind );
		if ( rig is null ) return false;
		pose = rig.NewPose(); other = rig.NewPose(); blend = rig.NewPose(); held = rig.NewPose();
		rot = new Rotation[rig.Count]; localRot = new Rotation[rig.Count];
		pos = new Vector3[rig.Count]; localPos = new Vector3[rig.Count];
		walk = GaitOf( mount, clips.Walk );
		run = GaitOf( mount, clips.Run );
		sprint = clips.Sprint != 0 ? GaitOf( mount, [clips.Sprint] ) : null;
		idleTime = System.Random.Shared.Float( 0, 4 );
		return true;
	}

	Gait GaitOf( MarathonMount mount, uint[] tags )
	{
		var found = tags.Select( mount.Clip ).ToArray();
		if ( found.Length == 0 || found.Any( x => x is null ) ) return null;
		return new Gait { Clips = found, Speeds = found.Select( c => mount.Stride( rig, c ) * Scale * kind.Size ).ToArray(), Duration = found[0].Duration };
	}

	/// <summary>Plays a whole-body clip once.</summary>
	/// <param name="hold">Stay on the last frame instead of blending back.</param>
	public float Play( uint clip, float speed = 1, float fadeIn = 0.12f, float fadeOut = 0.2f, bool hold = false )
	{
		if ( !Load() || clip == 0 || MarathonMount.Current?.Clip( clip ) is not { } c ) return 0;
		held.CopyFrom( pose ); // blend out of whatever is on screen
		Action = clip; ActionTime = 0; actionSpeed = speed; actionIn = fadeIn; actionOut = hold ? 0 : fadeOut; actionHold = hold;
		return c.Duration / speed;
	}

	EnemyFall fall;
	float fallAt = -1;
	Vector3[] before, speeds;
	Vector3 drift, wasAt;

	/// <summary>Plays a death clip as far as the body still stands, then lets it fall. Without one, or off the ground, it falls at once.</summary>
	/// <returns>How long the clip leads it.</returns>
	public float Die( uint clip )
	{
		if ( !Load() || fall is not null ) return 0;
		Velocity = 0;
		AimAt = LookAt = null;
		Airborne = false;
		fallAt = 0;
		if ( kind.Role == EnemyRole.Turret ) fallAt = float.MaxValue; // it stands bolted down
		var down = Scene.Trace.Ray( GameObject.Parent.WorldPosition + Vector3.Up * 20, GameObject.Parent.WorldPosition + Vector3.Down * 20 )
			.IgnoreGameObjectHierarchy( GameObject.Parent ).WithoutTags( "npc", "player", "ragdoll", "trigger" ).Run();
		if ( down.Hit && Play( clip, hold: true ) > 0 && fallAt == 0 ) fallAt = Falls( MarathonMount.Current.Clip( clip ) );
		return fallAt == float.MaxValue ? 0 : fallAt;
	}

	/// <summary>
	/// When a death clip starts to bring the body down. Its own landing can't be used: it lands on a flat floor where the
	/// enemy stood, with the hips still well up, and on real ground that shows as stopping in mid-air.
	/// </summary>
	float Falls( TigerClip clip )
	{
		if ( rig.Pelvis < 0 ) return clip.Duration;
		var turns = new Rotation[rig.Count];
		var places = new Vector3[rig.Count];
		var stood = rig.Skeleton.ModelPosition;
		void At( int frame ) { rig.Sample( clip, frame, other ); rig.Solve( other, turns, places ); }
		int last = clip.Frames - 1;
		if ( EnemyFall.IsHuman( rig.Skeleton ) )
		{
			for ( int i = 0; i < last; i++ )
			{
				At( i );
				if ( places[rig.Pelvis].z < stood[rig.Pelvis].z * 0.65f || places[rig.Chest].z < stood[rig.Chest].z * 0.6f ) return i / TigerClip.FramesPerSecond;
			}
			return last / TigerClip.FramesPerSecond;
		}
		// The Compiler hangs on parts that reach the ground, so its clip has to bring it down: until it is lowest.
		int lowest = last;
		float low = float.MaxValue;
		for ( int i = 0; i <= last; i++ )
		{
			At( i );
			if ( places[rig.Pelvis].z < low ) (low, lowest) = (places[rig.Pelvis].z, i);
		}
		return lowest / TigerClip.FramesPerSecond;
	}

	float sunk;

	/// <summary>
	/// The path mesh runs up to a foot over or under uneven ground, and what walks on it with it. This sets the feet on
	/// what is really there.
	/// </summary>
	void Stand( float dt )
	{
		if ( kind.Role is EnemyRole.Turret or EnemyRole.Drone || kind.Hover > 0 || !GameObject.Parent.IsValid() ) return;
		float want = 0;
		if ( !Airborne )
		{
			var at = GameObject.Parent.WorldPosition;
			var tr = Scene.Trace.Ray( at + Vector3.Up * 30, at + Vector3.Down * 20 )
				.IgnoreGameObjectHierarchy( GameObject.Parent )
				.WithTag( "solid" ).WithoutTags( "npc", "player", "playercontroller", "ragdoll", "trigger" ).Run();
			if ( tr.Hit && !tr.StartedSolid ) want = tr.HitPosition.z - at.z;
		}
		sunk = MathX.Lerp( sunk, want, MathF.Min( 1, dt * 12 ) );
		LocalPosition = LocalPosition.WithZ( sunk );
	}

	/// <summary>Follows how fast each bone moves, and hands them over to physics when the clip has done its part.</summary>
	void Fall( float dt )
	{
		before ??= new Vector3[rig.Count];
		speeds ??= new Vector3[rig.Count];
		var place = Renderer.WorldTransform;
		if ( dt > 0 && speeds.Length > 0 )
			for ( int i = 0; i < rig.Count; i++ )
			{
				var at = place.PointToWorld( pos[i] * Scale );
				speeds[i] = before[i] == default ? drift : (at - before[i]) / dt;
				before[i] = at;
			}
		if ( ActionTime < fallAt && Action != 0 || fallAt == float.MaxValue ) return;
		fall = new EnemyFall( GameObject.Parent, place, rig.Skeleton, rot, pos, speeds, Gun, rig.RightHand, BodyModelLoader.CarriedBy( kind.Model ) );
	}

	public void Fire() => fireTime = 0;

	protected override void OnUpdate()
	{
		if ( !Load() || !Renderer.IsValid() || Renderer.Model is null ) return;
		var mount = MarathonMount.Current;
		if ( mount is null ) return;
		if ( bones is null )
		{
			var all = Renderer.Model.Bones;
			bones = Enumerable.Range( 0, rig.Count ).Select( i => all.GetBone( BodyModelLoader.BoneName( rig.Skeleton, i ) ) ).ToArray();
		}

		if ( shownMood != Mood )
		{
			shownMood = Mood;
			for ( int i = 0; i < Renderer.Materials.Count; i++ )
				if ( mount.FaceFor( Renderer.Materials.GetOriginal( i ), Mood ) is { } face ) Renderer.Materials.SetOverride( i, face );
		}

		float dt = Time.Delta;
		thrust = default;
		if ( fall is not null )
		{
			fall.Read( Renderer.WorldTransform, rot, pos, Gun, dt );
			Write();
			Jet( mount, dt );
			shield?.Step( Scene.SceneWorld, dt, false, BoneWorld( EnemyShield.Bone ) );
			return;
		}
		if ( dt > 0 && fallAt < 0 ) { drift = Vector3.Lerp( drift, (WorldPosition - wasAt) / dt, MathF.Min( 1, dt * 15 ) ); wasAt = WorldPosition; }
		Stand( dt );
		Locomotion( mount, dt );
		Aim( mount, dt );

		if ( Action != 0 && mount.Clip( Action ) is { } action )
		{
			ActionTime += dt * actionSpeed;
			float length = action.Duration;
			float amount = actionIn > 0 ? Math.Clamp( ActionTime / actionIn, 0, 1 ) : 1;
			if ( actionOut > 0 ) amount = MathF.Min( amount, Math.Clamp( (length - ActionTime) / actionOut, 0, 1 ) );
			rig.Sample( action, MathF.Min( ActionTime, length ) * TigerClip.FramesPerSecond, other );
			if ( rig.IsChange( action ) ) pose.Add( other, amount );
			else pose.Blend( other, amount );
			float now = MathF.Min( ActionTime, length ) * TigerClip.FramesPerSecond;
			var burn = Curves( action, now, amount );
			thrust = (MathF.Max( thrust.Main, burn.Main ), MathF.Max( thrust.Boost, burn.Boost ), MathF.Max( thrust.Boots, burn.Boots ));
			if ( ActionTime >= length && !actionHold ) Action = 0;
		}

		if ( clips.Fire != 0 && mount.Clip( clips.Fire ) is { } fire && fireTime < fire.Duration )
		{
			rig.Sample( fire, fireTime * TigerClip.FramesPerSecond, other );
			if ( rig.IsChange( fire ) ) pose.Add( other, 1 );
			fireTime += dt;
		}

		rig.Solve( pose, rot, pos );
		if ( Action == 0 && aiming > 0.01f ) PointGun();
		if ( kind.Role == EnemyRole.Turret ) PointEye();
		if ( fallAt >= 0 ) Fall( dt );
		Write();
		Jet( mount, dt );
		if ( kind.Barrier <= 0 ) return;
		shield ??= new EnemyShield( mount, rig.Skeleton );
		shield.Step( Scene.SceneWorld, dt, Shielded, BoneWorld( EnemyShield.Bone ) );
	}

	(float Main, float Boost, float Boots) thrust;
	EnemyJets jets;
	Vector3 flight, lastPlace;

	/// <summary>How hard the hardest of its jets burns, 0 to 2.</summary>
	public float JetsBurning => jets?.Burning ?? 0;

	/// <summary>Whether it hangs on its jets when off the ground, instead of falling.</summary>
	bool Hovers => JetCatalog.Has( kind ) && Mood >= 0;

	static (float Main, float Boost, float Boots) Curves( TigerClip clip, float frame, float amount ) =>
		(clip.Curve( JetCatalog.Thrust, frame ) * amount, clip.Curve( JetCatalog.Boost, frame ) * amount, clip.Curve( JetCatalog.BootThrust, frame ) * amount);

	/// <summary>Burns the jets as hard as the clips on screen say.</summary>
	void Jet( MarathonMount mount, float dt )
	{
		if ( !JetCatalog.Has( kind ) ) return;
		if ( jets is null ) { jets = new EnemyJets( mount, kind ); lastPlace = WorldPosition; }
		if ( dt > 0 ) flight = Vector3.Lerp( flight, (WorldPosition - lastPlace) / dt, MathF.Min( 1, dt * 15 ) );
		lastPlace = WorldPosition;
		jets.Step( Scene.SceneWorld, dt, thrust, WorldRotation.Inverse * flight / Scale, Mood >= 0, kind.Size, BoneWorld );
	}

	protected override void OnDisabled()
	{
		jets?.Dispose();
		shield?.Dispose();
		fall?.Dispose();
	}

	void Locomotion( MarathonMount mount, float dt )
	{
		var local = WorldRotation.Inverse * Velocity.WithZ( 0 );
		float speed = local.Length;
		float walkSpeed = MathF.Max( WalkSpeed, 1 ), runSpeed = MathF.Max( RunSpeed, walkSpeed + 1 ), sprintSpeed = MathF.Max( SprintSpeed, runSpeed + 1 );

		moving = MathX.Approach( moving, speed > 8 ? 1 : 0, dt * 5 );
		running = MathX.Approach( running, run is null ? 0 : speed.LerpInverse( walkSpeed * 1.15f, runSpeed * 0.8f ), dt * 5 );
		sprinting = MathX.Approach( sprinting, sprint is not null && local.x > speed * 0.8f && speed > MathX.Lerp( run is null ? walkSpeed : runSpeed, sprintSpeed, 0.4f ) ? 1 : 0, dt * 4 );
		if ( speed > 8 ) heading = Vector2.Lerp( heading, new Vector2( local.x, local.y ) / speed, MathF.Min( 1, dt * 8 ) );
		if ( heading.Length < 0.1f ) heading = new Vector2( 1, 0 );

		idleTime += dt;
		if ( mount.Clip( clips.Stand ) is { } stand )
		{
			// It unfolds once and stays that way; everything else is laid over that.
			standing += dt;
			rig.Sample( stand, MathF.Min( standing, stand.Duration ) * TigerClip.FramesPerSecond, pose );
			if ( mount.Clip( clips.Idle ) is { } stir )
			{
				rig.Sample( stir, idleTime % MathF.Max( stir.Duration, 0.03f ) * TigerClip.FramesPerSecond, other );
				pose.Add( other, 1 );
			}
		}
		else if ( mount.Clip( clips.Idle ) is { } idle ) rig.Sample( idle, idleTime % MathF.Max( idle.Duration, 0.03f ) * TigerClip.FramesPerSecond, pose );
		if ( mount.Clip( clips.Overlay ) is { } over )
		{
			rig.Sample( over, idleTime % MathF.Max( over.Duration, 0.03f ) * TigerClip.FramesPerSecond, other );
			pose.Add( other, 1 );
		}

		// Turning on the spot steps the feet round.
		float yaw = WorldRotation.Yaw();
		turnRate = MathX.Lerp( turnRate, dt > 0 ? MathX.DeltaDegrees( lastYaw, yaw ) / dt : 0, MathF.Min( 1, dt * 6 ) );
		lastYaw = yaw;
		if ( turnTime < 0 && moving < 0.2f && MathF.Abs( turnRate ) > 40 ) { turnTime = 0; turnClip = turnRate > 0 ? clips.TurnLeft : clips.TurnRight; }
		if ( turnTime >= 0 )
		{
			if ( mount.Clip( turnClip ) is { } turn && turnTime < turn.Duration )
			{
				rig.Sample( turn, turnTime * TigerClip.FramesPerSecond, other );
				float fade = MathF.Min( 1, MathF.Min( turnTime / 0.12f, (turn.Duration - turnTime) / 0.15f ) );
				if ( rig.IsChange( turn ) ) pose.Add( other, fade ); else pose.Blend( other, fade );
				turnTime += dt;
			}
			else turnTime = -1;
		}

		if ( moving > 0.001f && walk is not null )
		{
			float covers = Covers( walk );
			if ( run is not null ) covers = MathX.Lerp( covers, Covers( run ), running );
			float duration = MathX.Lerp( walk.Duration, (run ?? walk).Duration, running );
			if ( sprint is not null ) { covers = MathX.Lerp( covers, sprint.Speeds[0], sprinting ); duration = MathX.Lerp( duration, sprint.Duration, sprinting ); }
			// The feet move at the speed the body does.
			phase = (phase + dt / MathF.Max( duration, 0.1f ) * Math.Clamp( speed / MathF.Max( covers, 1 ), 0.4f, 1.8f )) % 1f;

			Directions( walk, blend );
			if ( run is not null && running > 0.001f ) { Directions( run, held2 ??= rig.NewPose() ); blend.Blend( held2, running ); }
			if ( sprint is not null && sprinting > 0.001f ) { rig.Sample( sprint.Clips[0], phase * (sprint.Clips[0].Frames - 1), other ); blend.Blend( other, sprinting ); }
			pose.Blend( blend, moving * moving * (3 - 2 * moving) );
		}

		if ( !Airborne && airTime > 0.4f && Hovers && Action == 0 ) Play( JetCatalog.HoverLand );
		airTime = Airborne ? airTime + dt : 0;
		air = MathX.Approach( air, airTime > 0.15f ? 1 : 0, dt * 6 );
		if ( air > 0 && mount.Clip( Hovers ? JetCatalog.Hover : clips.Airborne ) is { } fall )
		{
			float frame = idleTime % MathF.Max( fall.Duration, 0.03f ) * TigerClip.FramesPerSecond;
			thrust = Curves( fall, frame, air );
			rig.Sample( fall, frame, other );
			if ( rig.IsChange( fall ) ) pose.Add( other, air ); else pose.Blend( other, air );
		}
	}

	EnemyRig.Pose held2;

	(int A, int B, float T) Quarter()
	{
		// Front 0, back 1, left 2, right 3.
		float angle = MathF.Atan2( heading.y, heading.x ).RadianToDegree();
		float around = (angle + 360) % 360 / 90;
		int[] ring = [0, 2, 1, 3];
		int i = (int)around % 4;
		return (ring[i], ring[(i + 1) % 4], around - MathF.Floor( around ));
	}

	float Covers( Gait gait )
	{
		if ( gait.Clips.Length < 4 ) return gait.Speeds[0];
		var (a, b, t) = Quarter();
		return MathX.Lerp( gait.Speeds[a], gait.Speeds[b], t );
	}

	void Directions( Gait gait, EnemyRig.Pose into )
	{
		if ( gait.Clips.Length < 4 ) { rig.Sample( gait.Clips[0], phase * (gait.Clips[0].Frames - 1), into ); return; }
		var (a, b, t) = Quarter();
		rig.Sample( gait.Clips[a], phase * (gait.Clips[a].Frames - 1), into );
		if ( t < 0.02f ) return;
		rig.Sample( gait.Clips[b], phase * (gait.Clips[b].Frames - 1), other );
		into.Blend( other, t );
	}

	/// <summary>The aim grids: five columns from down to up, and a row for every 45° the body is turned away.</summary>
	static readonly float[] Columns = [-50, -20, 0, 20, 50];

	void Aim( MarathonMount mount, float dt )
	{
		var target = AimAt ?? LookAt;
		float wantYaw = 0, wantPitch = 0;
		if ( target is { } at )
		{
			var eye = WorldPosition + Vector3.Up * rig.Skeleton.ModelPosition[rig.Head >= 0 ? rig.Head : 0].z * Scale * kind.Size;
			var to = WorldRotation.Inverse * (at - eye);
			var angles = to.EulerAngles;
			wantYaw = Math.Clamp( MathX.DeltaDegrees( 0, angles.yaw ), -80, 80 );
			wantPitch = Math.Clamp( -MathX.DeltaDegrees( 0, angles.pitch ), -55, 55 );
		}
		aimYaw = MathX.Lerp( aimYaw, wantYaw, MathF.Min( 1, dt * 12 ) );
		aimPitch = MathX.Lerp( aimPitch, wantPitch, MathF.Min( 1, dt * 12 ) );
		aiming = MathX.Approach( aiming, AimAt.HasValue && sprinting < 0.5f ? 1 : 0, dt * 5 );

		if ( aiming > 0.01f ) Grid( mount.Clip( clips.Aim ), aiming );
		if ( target.HasValue || MathF.Abs( aimYaw ) > 1 ) Grid( mount.Clip( clips.Look ), 1 );
	}

	/// <summary>
	/// A runner's grids lie the other way round: five rows from down to up, each of eleven columns from right to left. The
	/// middle column will do, as the chest is turned to the target afterwards.
	/// </summary>
	void RunnerGrid( TigerClip grid, float amount )
	{
		float row = Math.Clamp( 2 + aimPitch / 30f, 0, 4 );
		int r = Math.Min( (int)row, 3 );
		foreach ( var (y, weight) in new[] { (r, 1 - (row - r)), (r + 1, row - r) } )
		{
			if ( weight < 0.01f ) continue;
			rig.Sample( grid, y * 11 + 5, other );
			pose.Add( other, weight * amount );
		}
	}

	void Grid( TigerClip grid, float amount )
	{
		if ( kind.Role == EnemyRole.Runner && grid is { Frames: 55 } ) { RunnerGrid( grid, amount ); return; }
		if ( grid is null || grid.Frames % 5 != 0 ) return;
		int rows = grid.Frames / 5, middle = (rows - 1) / 2;
		float row = Math.Clamp( middle + aimYaw / 45f, 0, rows - 1 );
		float column = 0;
		for ( int i = 0; i < 4; i++ )
			if ( aimPitch >= Columns[i] ) column = i + Math.Clamp( (aimPitch - Columns[i]) / (Columns[i + 1] - Columns[i]), 0, 1 );
		int r = Math.Min( (int)row, rows - 2 ), c = Math.Min( (int)column, 3 );
		float rt = row - r, ct = column - c;
		void Corner( int y, int x, float weight )
		{
			if ( weight < 0.01f ) return;
			rig.Sample( grid, y * 5 + x, other );
			pose.Add( other, weight * amount );
		}
		Corner( r, c, (1 - rt) * (1 - ct) );
		Corner( r, c + 1, (1 - rt) * ct );
		Corner( r + 1, c, rt * (1 - ct) );
		Corner( r + 1, c + 1, rt * ct );
	}

	/// <summary>The turret's middle bone, its gun: the only one that has to look where it shoots.</summary>
	const int TurretEye = 12;

	void PointEye()
	{
		if ( AimAt is not { } at || rig.Count <= TurretEye || kind.Size <= 0 ) return;
		var to = WorldTransform.PointToLocal( at ) / Scale - pos[TurretEye];
		if ( to.Length > 0.3f && to.x > 0 ) rot[TurretEye] = Rotation.Slerp( rot[TurretEye], Rotation.LookAt( to.Normal ), aiming );
	}

	/// <summary>
	/// The game's grids move the body but leave the gun hand level: the game points that at the
	/// target itself. So does this, turning the chest for the part the feet haven't turned.
	/// </summary>
	void PointGun()
	{
		int hand = rig.RightHand, chest = rig.Chest;
		if ( hand < 0 || chest < 0 || Gun is null ) return;
		var s = rig.Skeleton;

		void Locals()
		{
			for ( int b = 0; b < rig.Count; b++ )
			{
				int p = s.Parent[b];
				if ( p < 0 ) { localRot[b] = rot[b]; localPos[b] = pos[b]; continue; }
				localRot[b] = rot[p].Inverse * rot[b];
				localPos[b] = rot[p].Inverse * (pos[b] - pos[p]);
			}
		}

		Locals();
		// How the left hand holds the gun before anything is turned.
		int left = rig.LeftHand;
		var grip = new Transform( pos[hand], rot[hand] );
		var hold = left >= 0 ? grip.ToLocal( new Transform( pos[left], rot[left] ) ) : default;

		var twist = Rotation.FromYaw( aimYaw * aiming );
		rot[chest] = twist * rot[chest];
		rig.Reseat( chest, localRot, localPos, rot, pos );

		// The gun's muzzle runs along the hand's forward; bring that onto the line to the target.
		var want = Rotation.From( -aimPitch, aimYaw, 0 );
		if ( AimAt is { } at )
		{
			var to = WorldTransform.PointToLocal( at ) / (Scale * kind.Size) - pos[hand];
			if ( to.Length > 1f ) want = Rotation.LookAt( to.Normal );
		}
		float roll = rot[hand].Roll();
		var aimed = want * Rotation.FromRoll( roll );
		rot[hand] = Rotation.Slerp( rot[hand], aimed, aiming );
		rig.Reseat( hand, localRot, localPos, rot, pos );

		if ( left < 0 ) return;
		var goal = new Transform( pos[hand], rot[hand] ).ToWorld( hold );
		Reach( left, goal, aiming );
	}

	/// <summary>Two-bone solve: puts a wrist somewhere by bending the elbow, keeping the elbow on the side it was.</summary>
	void Reach( int wrist, Transform goal, float amount )
	{
		var s = rig.Skeleton;
		int fore = s.Parent[wrist], upper = fore > 0 ? s.Parent[fore] : -1;
		if ( upper <= 0 ) return;
		Vector3 a = pos[upper], b = pos[fore], c = pos[wrist];
		var target = Vector3.Lerp( c, goal.Position, amount );
		float ab = (b - a).Length, bc = (c - b).Length;
		var line = target - a;
		float reach = Math.Clamp( line.Length, MathF.Abs( ab - bc ) + 0.001f, ab + bc - 0.001f );
		if ( line.Length < 0.001f || ab < 0.001f || bc < 0.001f ) return;
		line = line.Normal;
		var side = b - a;
		side = (side - line * Vector3.Dot( side, line )).Normal;
		if ( side.Length < 0.5f ) return;
		float along = (ab * ab + reach * reach - bc * bc) / (2 * reach);
		var elbow = a + line * along + side * MathF.Sqrt( MathF.Max( 0, ab * ab - along * along ) );
		var end = a + line * reach;

		// Local offsets below each joint, taken before the arm moves.
		for ( int i = upper; i < rig.Count; i++ )
		{
			int p = s.Parent[i];
			if ( p < 0 ) continue;
			localRot[i] = rot[p].Inverse * rot[i];
			localPos[i] = rot[p].Inverse * (pos[i] - pos[p]);
		}
		rot[upper] = Rotation.FromToRotation( (b - a).Normal, (elbow - a).Normal ) * rot[upper];
		rig.Reseat( upper, localRot, localPos, rot, pos );
		rot[fore] = Rotation.FromToRotation( (pos[wrist] - pos[fore]).Normal, (end - pos[fore]).Normal ) * rot[fore];
		rig.Reseat( fore, localRot, localPos, rot, pos );
		rot[wrist] = Rotation.Slerp( rot[wrist], goal.Rotation, amount );
		rig.Reseat( wrist, localRot, localPos, rot, pos );
	}

	void Write()
	{
		for ( int i = 0; i < rig.Count; i++ )
			if ( bones[i] is { } bone )
				Renderer.SetBoneTransform( bone, new Transform( pos[i] * Scale, rot[i], i == EnemyShield.Bone && kind.Barrier > 0 && !Shielded ? 0.001f : 1 ) ); // the cubes at the sheet's corners go with it

		if ( Gun.IsValid() && rig.Grip >= 0 && fall is null )
			Gun.LocalTransform = new Transform( pos[rig.Grip] * Scale, rot[rig.Grip] );
	}

	/// <summary>A bone's place in the world in the pose on screen.</summary>
	public Transform BoneWorld( int bone ) =>
		rig is null || bone < 0 ? WorldTransform : Renderer.WorldTransform.ToWorld( new Transform( pos[bone] * Scale, rot[bone] ) );

	public Vector3 HeadPosition => BoneWorld( rig?.Head ?? -1 ).Position;
	public Vector3 LeftHandPosition => BoneWorld( rig?.LeftHand ?? -1 ).Position;
	public Vector3 ChestPosition => BoneWorld( rig?.Chest ?? -1 ).Position;
}
