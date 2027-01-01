namespace IWEngine;

// Pulling oneself up onto ledges and over walls
public abstract partial class PlayerMove
{
	/// <summary>Between what one can step on and what's out of reach.</summary>
	internal const float LeastLedge = 20, MostLedge = 66;
	/// <summary>Nobody has to pull themselves up on what they can jump on.</summary>
	const float JumpsOnto = 38;
	/// <summary>How far ahead of someone's middle the games look for marks, how much from the side they can be, and how far one can look around.</summary>
	const float MarkReach = 35, MarkBehind = 15, MostTurn = 60;
	const float LedgeReach = 26, LedgeWide = 6;
	/// <summary>How far past the edge one gets, and then over it and down on the other side.</summary>
	const float PastMark = 2, PastEdge = 10, OverFar = 31, OverDown = 18;
	/// <summary>How long before the end one crouches when there's no room to stand.</summary>
	const float DuckTime = 0.25f;
	/// <summary>Nobody jumps over a wall when there's nothing behind it for this far down.</summary>
	const float MostDrop = 150;
	const float LookTime = 0.05f;

	/// <summary>One part of a climb.</summary>
	/// <param name="Top">How high it goes, for those who go up and down again at once.</param>
	readonly record struct ClimbPart( Pose Pose, float Time, Vector3 From, Vector3 To, float Top );

	ClimbPart[] _climb;
	float _climbed;
	(Vector3 Top, Vector3? Behind)? _ledge;
	RealTimeSince _sinceLooked = 1, _sinceHands = 10;

	/// <summary>Whether players can climb over things in this game.</summary>
	private protected virtual bool Vaults => false;
	/// <summary>Whether this player is one of those who get over things in no time.</summary>
	private protected virtual bool VaultsFast => false;
	/// <summary>How long a climb takes, of what the animation does.</summary>
	private protected virtual float VaultScale => 1;
	private protected virtual void HearVault() { }
	/// <summary>Tell everyone else about it.</summary>
	private protected virtual void ShareVault( int up, int over, float upTime, float overTime ) { }

	internal bool IsClimbing => _climb is not null;
	/// <summary>There's something to climb right in front of them.</summary>
	internal bool CanClimb => !IsProxy && IsUsed && _climb is null && _ledge is not null;

	/// <summary>Seconds since the hands were last needed for climbing. They hold on to the gun when only the legs have to do something.</summary>
	internal float SinceHands => _climb is { } parts && NeedsHands( Game, parts[0].Pose ) ? 0f : (float)_sinceHands;
	internal static bool NeedsHands( IWMount game, Pose? climb ) => climb is { } pose && game?.Moves.Values.FirstOrDefault()?.Names.KeepsGun.Contains( pose ) != true;
	internal static float HandsFree( PlayerController player ) => player.IsValid() && player.Mode is PlayerMove move ? move.SinceHands : 10;

	/// <summary>What the body does for that, and how much of it is done.</summary>
	internal (Pose Pose, float Share)? Vault
	{
		get
		{
			if ( _climb is not { } parts ) return null;
			var (part, share) = PartAt( parts );
			// The animation of the body can go on for longer than the climb does
			return (part.Pose, _clips?.Paths.GetValueOrDefault( part.Pose ) is { } path ? share * path.BodyShare : share);
		}
	}

	(ClimbPart Part, float Share) PartAt( ClimbPart[] parts )
	{
		float time = _climbed;
		foreach ( var part in parts )
		{
			if ( time < part.Time ) return (part, time / part.Time);
			time -= part.Time;
		}
		return (parts[^1], 1);
	}

	/// <summary>The animation for something of a height. The games have one for every six inches.</summary>
	internal static Pose UpPose( float height ) => Pose.ClimbUp57 + Math.Clamp( (int)MathF.Round( (57 - height) / 6 ), 0, 6 );
	internal static Pose OverPose( float height ) => height > 42 ? Pose.VaultHigh : height > 30 ? Pose.VaultMid : Pose.VaultLow;
	internal static bool IsVault( Pose pose ) => pose is >= Pose.ClimbUp57 and <= Pose.FastVaultLow;

	SoldierClips _clips => Game?.Moves.Values.FirstOrDefault();

	void TendClimb( Vector3 input )
	{
		if ( _climb is not null ) return;
		if ( !Vaults || _clips is null || Stance != Stance.Standing || IsFrozen || IsDown ) _ledge = null;
		else if ( _sinceLooked > LookTime ) (_ledge, _sinceLooked) = (FindLedge(), 0);
		if ( _ledge is not { } ledge || !Input.Pressed( "jump" ) || input.x <= 0 && !Controller.IsOnGround ) return;

		var feet = Controller.WorldPosition;
		float height = ledge.Top.z - feet.z;
		Pose fast( Pose pose ) => VaultsFast && _clips.Paths.ContainsKey( pose + (Pose.FastClimbUp57 - Pose.ClimbUp57) ) ? pose + (Pose.FastClimbUp57 - Pose.ClimbUp57) : pose;
		ClimbPart part( Pose pose, Vector3 from, Vector3 to ) => new( pose, MathF.Max( 0.1f, (_clips.Paths.GetValueOrDefault( pose )?.Length ?? 0.4f) * VaultScale ), from, to, ledge.Top.z );
		if ( ledge.Behind is not { } behind ) _climb = [part( fast( UpPose( height ) ), feet, ledge.Top )];
		else if ( _clips.Names.VaultsAtOnce ) _climb = [part( OverPose( height ), feet, behind )];
		else _climb = [part( fast( UpPose( height ) ), feet, ledge.Top ), part( fast( OverPose( height ) ), ledge.Top, behind )];
		(_climbed, _ledge) = (0, null);
		_way = (ledge.Top - feet).WithZ( 0 ).EulerAngles.yaw;
		HearVault();
		ShareVault( (int)_climb[0].Pose, _climb.Length > 1 ? (int)_climb[1].Pose : -1, _climb[0].Time, _climb.Length > 1 ? _climb[1].Time : 0 );
	}

	float _way;

	/// <summary>Someone else climbs over something. Where they are comes from their own computer.</summary>
	internal void ShowVault( int up, int over, float upTime, float overTime )
	{
		if ( !IsVault( (Pose)up ) ) return;
		var first = new ClimbPart( (Pose)up, Math.Clamp( upTime, 0.1f, 2 ), default, default, 0 );
		_climb = IsVault( (Pose)over ) ? [first, new( (Pose)over, Math.Clamp( overTime, 0.1f, 2 ), default, default, 0 )] : [first];
		_climbed = 0;
		HearVault();
	}

	void EndClimb()
	{
		if ( _climb is not null && !IsProxy && Controller.IsValid() && Controller.Body.IsValid() ) Controller.Body.MotionEnabled = true;
		if ( SinceHands <= 0 ) _sinceHands = 0;
		(_climb, _ledge) = (null, null);
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		EndClimb();
	}

	/// <summary>The top of what is in front of the player, and the place behind it when it's thin enough to go over.</summary>
	(Vector3 Top, Vector3? Behind)? FindLedge()
	{
		var (feet, ahead) = (Controller.WorldPosition, Rotation.FromYaw( Controller.EyeAngles.yaw ).Forward);
		SceneTrace trace( Vector3 from, Vector3 to, float side, float high ) => Scene.Trace.Box( new BBox( new Vector3( -side, -side, 0 ), new Vector3( side, side, high ) ), from, to ).IgnoreGameObjectHierarchy( Controller.GameObject );
		SceneTraceResult look( Vector3 from, Vector3 to, float side, float high ) => trace( from, to, side, high ).WithTag( "world" ).WithoutTags( "trigger", "ladder" ).Run();
		// What nobody can walk through, such as the edge of a map, also stops those who climb
		bool isFree( Vector3 from, Vector3 to, float side, float high ) => trace( from, to, side, high ).WithCollisionRules( Controller.Tags ).Run() is { Hit: false, StartedSolid: false };

		Vector3 edge, way;
		bool isMarked = false, mayGoOver = true;
		if ( Scene.GetAllComponents<ClimbMarks>().ToArray() is { Length: > 0 } maps )
		{
			if ( maps.Select( x => x.Find( feet - ahead * MarkBehind, feet + ahead * MarkReach, MostLedge ) ).FirstOrDefault( x => x is not null ) is not { } mark ) return null;
			way = -mark.Normal.WithZ( 0 ).Normal;
			if ( Vector3.Dot( way, ahead ) < MathF.Cos( MostTurn.DegreeToRadian() ) ) return null;
			(edge, isMarked, mayGoOver) = (mark.At, true, mark.Over);
		}
		else
		{
			// Other maps don't say where, so it's whatever is in the way and isn't just a slope
			var wall = look( feet + Vector3.Up * LeastLedge, feet + Vector3.Up * LeastLedge + ahead * LedgeReach, LedgeWide, 30 );
			if ( !wall.Hit || wall.StartedSolid || wall.Normal.z > 0.3f || Vector3.Dot( wall.Normal, ahead ) > -0.6f ) return null;
			way = -wall.Normal.WithZ( 0 ).Normal;
			edge = wall.EndPosition + way * LedgeWide;
		}

		var onto = edge.WithZ( feet.z ) + way * (isMarked ? PastMark : PastEdge);
		var (high, low) = (onto + Vector3.Up * (MostLedge + 4), onto + Vector3.Up * LeastLedge);
		// Railings are thin, and may only be solid for players
		var top = isMarked ? trace( high, low, 12, 2 ).WithCollisionRules( Controller.Tags ).Run() : look( high, low, LedgeWide, 2 );
		if ( !top.Hit || top.StartedSolid || top.Normal.z < 0.7f ) return null;
		var at = top.EndPosition + Vector3.Up;
		if ( at.z - feet.z > MostLedge ) return null;
		// Room above the head, and for a crouched player up there
		float room = CrouchHeight - 2;
		if ( !isFree( feet + Vector3.Up * 2, feet.WithZ( at.z ), 10, room ) || !isFree( at, at + Vector3.Up, 12, room ) ) return null;
		var beyond = at + way * OverFar;
		var behind = beyond + Vector3.Down * OverDown;
		bool goesOver = mayGoOver && isFree( at, beyond, 10, room ) && isFree( beyond, behind, 12, room ) && look( behind, behind + Vector3.Down * MostDrop, LedgeWide, 2 ).Hit;
		if ( !_clips.Names.VaultsAtOnce )
		{
			if ( goesOver ) return (at, behind);
			// With both feet on it, or one slides off again
			var further = at + way * (PastEdge - PastMark);
			if ( !isMarked || !isFree( at + Vector3.Up * 6, further + Vector3.Up * 6, 12, room - 6 ) ) return (at, null);
			var floor = trace( further + Vector3.Up * 6, further + Vector3.Down * 6, 12, 2 ).WithCollisionRules( Controller.Tags ).Run();
			return (floor.Hit && !floor.StartedSolid && floor.Normal.z >= 0.7f ? floor.EndPosition + Vector3.Up : at, null);
		}

		// All the way down to the ground again, and further onto what is wide enough
		if ( goesOver )
		{
			var ground = trace( behind, beyond.WithZ( feet.z ), 12, room ).WithCollisionRules( Controller.Tags ).Run();
			return (at, ground.EndPosition);
		}
		if ( at.z - feet.z < JumpsOnto ) return null;
		float more = (_clips.Paths.GetValueOrDefault( UpPose( at.z - feet.z ) )?.Far ?? 0) - Vector3.Dot( at - feet, way );
		return (more > 0 && isFree( at, at + way * more, 12, room ) && look( at + way * more, at + way * more + Vector3.Down * 4, LedgeWide, 2 ).Hit ? at + way * more : at, null);
	}

	/// <summary>The way that the game's own animation takes, fitted to what is really there.</summary>
	Vector3 PlaceAt( ClimbPart part, float share )
	{
		if ( _clips?.Paths.GetValueOrDefault( part.Pose ) is not { } path ) return Vector3.Lerp( part.From, part.To, share );
		var (along, high, isUp) = path.At( share );
		var at = Vector3.Lerp( part.From, part.To, along, false );
		// How high it goes by itself: first up, and then down to where it ends
		float top = path.Peak <= 0 ? part.From.z : path.End > 1 ? part.To.z + path.Peak - path.End : part.Top;
		float z = isUp ? part.From.z + high / MathF.Max( 1, path.Peak ) * (top - part.From.z) : part.To.z + (high - path.End) / MathF.Max( 1, path.Peak - path.End ) * (top - part.To.z);
		return at.WithZ( z );
	}

	public override void PrePhysicsStep()
	{
		base.PrePhysicsStep();
		if ( _climb is not { } parts || IsProxy ) return;
		_climbed += Time.Delta;
		var (part, share) = PartAt( parts );
		// Like in the game, nothing gets in the way: some first go down on their knees, which is into the ground
		if ( Controller.Body.IsValid() ) Controller.Body.MotionEnabled = false;
		Controller.WorldPosition = PlaceAt( part, share );
		float left = parts.Sum( x => x.Time ) - _climbed;
		bool isDone = left <= 0;
		// Under something low. Before getting there, as whoever stands in a ceiling gets thrown out of it
		if ( left < DuckTime && Stance == Stance.Standing && !Fits( CrouchHeight, HeightOf( Stance.Standing ), parts[^1].To ) ) Change( Stance.Crouched );
		if ( !isDone && !IsDown ) return;
		EndClimb();
		if ( Controller.Body.IsValid() ) Controller.Body.Velocity = Vector3.Zero;
	}

	/// <summary>Others are only seen climbing.</summary>
	void TendVault()
	{
		if ( _climb is not { } parts ) return;
		if ( !IsProxy )
		{
			// The neck only turns so far with both hands on a wall
			var eyes = Controller.EyeAngles;
			Controller.EyeAngles = eyes with { yaw = _way + Math.Clamp( MathX.DeltaDegrees( _way, eyes.yaw ), -MostTurn, MostTurn ) };
			return;
		}
		_climbed += Time.Delta;
		if ( _climbed >= parts.Sum( x => x.Time ) ) EndClimb();
	}
}
