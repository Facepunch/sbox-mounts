using Sandbox.Animation;

namespace CreationEngine;

/// <summary>
/// A game's animations as they're played by a body that isn't from it, on top of whatever that does otherwise.
/// </summary>
sealed class BodyMoves
{
	const string Skeleton = "models/citizen_human/animgraphs/human.skel", Root = "root_IK";

	/// <summary>
	/// Those that have all of the spine also have the face, which isn't animated. This one has none of that and all of the
	/// arms, but just some of the spine, so it's applied until that's all of it as well.
	/// </summary>
	const string UpperBody = "human_firstperson";
	const int MaskRepeats = 8;

	const string AimPitch = "aim_body_pitch", AimYaw = "aim_body_yaw";
	const float MaxPitch = 60, MaxYaw = 60;

	/// <summary>How long reading can take, in seconds. It's dropped along with the game that's played, and tried again after that.</summary>
	const float MaxReadTime = 10;

	public const string Weight = "creation_weight", Aim = "creation_aim";

	/// <summary>
	/// What's read of a game on another thread.
	/// </summary>
	sealed class Reading
	{
		public readonly RealTimeSince Started = 0;
		public BodySource Source;
		public RetargetedClip[] Clips;
		public Exception Error;

		/// <summary>The rest is only there once it's done.</summary>
		public volatile bool IsDone;

		/// <summary>Whether there's nothing left to do, and what came of it.</summary>
		public bool IsUsed;
		public BodyMoves Moves;

		public void Read( CreationMount host, string style, BodyBone[] bones )
		{
			try
			{
				if ( host.ReadBody( style ) is { } source )
					(Source, Clips) = (source, Retarget( source, bones ));
			}
			catch ( Exception ex )
			{
				Error = ex;
			}
			IsDone = true;
		}
	}

	// What it takes to make them is only done once for each.
	static readonly Dictionary<string, Reading> found = [];

	readonly Dictionary<Graph, Graph> graphs = [];
	readonly Clip[] clips;
	readonly string[] timeNames, amountNames;

	/// <summary>
	/// What can be played, starting with what's done while there's nothing else to do. What can be followed by itself is
	/// there twice.
	/// </summary>
	public RetargetedClip[] Played { get; }

	/// <summary>Which of those are for shooting and when things happen in them, or null if it isn't shot.</summary>
	public RangedAttack Timing { get; }

	/// <summary>Whether it's the left hand that holds the weapon.</summary>
	public bool IsLeftHanded { get; }

	/// <summary>Whether the rest of the body has to turn along to aim further to the right.</summary>
	public bool IsSideways { get; }

	public string TimeOf( int played ) => timeNames[played];
	public string AmountOf( int played ) => amountNames[played];

	/// <summary>What's played by its name, or null if there's no such thing.</summary>
	public RetargetedClip Find( string name ) => Played.FirstOrDefault( x => x.Name == name );

	/// <summary>The animations of a game for a kind of weapon, or null if there are none, or none yet.</summary>
	public static BodyMoves Find( string mount, string style )
	{
		if ( string.IsNullOrEmpty( mount ) || string.IsNullOrEmpty( style ) || Sandbox.Mounting.Directory.Get( mount ) is not CreationMount { IsMounted: true } host )
			return null;

		var key = $"{mount}/{style}";
		var skeleton = Sandbox.Animation.Skeleton.Load( Skeleton );
		if ( !skeleton.IsValid() )
			return null;

		var reading = found.GetValueOrDefault( key );
		bool isLost = reading is not null && !reading.IsDone && reading.Started > MaxReadTime;
		if ( reading is null || isLost || reading.Moves is { } made && !made.clips.All( x => x.IsValid() ) )
		{
			found[key] = reading = new Reading();
			var (read, bones) = (reading, skeleton.Bones.Select( x => new BodyBone( x.Name, x.ParentIndex, x.Transform ) ).ToArray());
			if ( BodyRetarget.Supports( bones.Select( x => x.Name ) ) )
				_ = GameTask.RunInThreadAsync( () => read.Read( host, style, bones ) );
			else
				reading.IsDone = true;
		}

		if ( reading.IsDone && !reading.IsUsed )
		{
			reading.IsUsed = true;
			if ( reading.Error is not null )
				Log.Warning( $"Bodies can't have the {style} animations of {mount}: {reading.Error.Message}" );
			else if ( reading.Clips is not null )
				reading.Moves = new BodyMoves( reading, skeleton );

			// What it was made out of isn't needed for anything else.
			(reading.Source, reading.Clips) = (null, null);
		}
		return reading.Moves;
	}

	/// <summary>Forget about what's from a game that's no longer there. Bodies that still use it keep it.</summary>
	public static void Forget( string mount )
	{
		foreach ( var key in found.Keys.Where( x => x.StartsWith( $"{mount}/" ) ).ToArray() )
			found.Remove( key );
	}

	static RetargetedClip[] Retarget( BodySource source, BodyBone[] bones )
	{
		// The right hand is on the string from when the arrow is, until it's let go.
		const float LetGo = 0.2f;
		var timing = source.Timing;
		float Drawing( float time ) => Ease( (time - timing.AttachTime) / Math.Max( timing.NockTime - timing.AttachTime, 0.01f ) );
		float Releasing( float time ) => Ease( 1 - (time - timing.ReleaseTime) / LetGo );
		float ContactAt( string clip, float time ) => clip == timing.DrawClip ? Drawing( time ) : clip == timing.ReleaseClip ? Releasing( time ) : clip == timing.HoldClip ? 1 : 0;

		var retarget = new BodyRetarget( source, bones );
		return source.Clips.Select( x => retarget.Retarget( x, time => ContactAt( x.Name, time ) ) ).ToArray();
	}

	BodyMoves( Reading reading, Skeleton skeleton )
	{
		(Timing, IsLeftHanded, IsSideways) = (reading.Source.Timing, reading.Source.IsLeftHanded, reading.Source.IsSideways);
		var all = reading.Clips.Select( x => (Retargeted: x, Clip: Create( x, skeleton )) ).ToArray();
		var played = all.Concat( all.Where( x => x.Retargeted.IsRepeated ) ).ToArray();
		Played = played.Select( x => x.Retargeted ).ToArray();
		clips = played.Select( x => x.Clip ).ToArray();
		timeNames = Played.Select( ( _, i ) => $"creation_{i}_time" ).ToArray();
		amountNames = Played.Select( ( _, i ) => $"creation_{i}_amount" ).ToArray();
	}

	static Clip Create( RetargetedClip retargeted, Skeleton skeleton )
	{
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = retargeted.FrameRate };
		foreach ( var frame in retargeted.Frames )
			builder.AddFrame( frame );

		// The clip has them from now on.
		retargeted.Frames = null;
		return builder.Create( $"creation_{retargeted.Name}.anim" );
	}

	public static float Ease( float amount ) => BodyRetarget.Ease( amount );

	/// <summary>
	/// What has a body do all that it does now, with these on top, or null if it can't.
	/// </summary>
	public Graph GraphFor( SkinnedModelRenderer body )
	{
		if ( body.Animation.Graph is not { IsValid: true } inner || !body.Animation.IsValid || body.Model is null || !BodyRetarget.Supports( body.Model.Bones.AllBones.Select( x => x.Name ) ) )
			return null;
		if ( graphs.TryGetValue( inner, out var graph ) && (graph is null || graph.IsValid) )
			return graph;

		try
		{
			// It's shared by bodies, so what it starts out with is what's authored, and not what one of them has.
			var world = new SceneWorld();
			try
			{
				var model = new SceneModel( world, body.Model, global::Transform.Zero );
				model.Animation.Graph = inner;
				model.Update( 0 );
				graph = Build( inner, model.Animation.IsValid ? model.Animation.Parameters : body.Animation.Parameters );
				model.Delete();
			}
			finally
			{
				world.Delete();
			}
		}
		catch ( Exception ex ) when ( ex is ArgumentException or InvalidOperationException )
		{
			Log.Warning( $"{inner.Name} can't be animated on top of: {ex.Message}" );
			graph = null;
		}
		return graphs[inner] = graph;
	}

	Graph Build( Graph inner, GraphParameters values )
	{
		var builder = new GraphBuilder().WithSkeleton( Sandbox.Animation.Skeleton.Load( Skeleton ) );

		// Those of graphs inside of others are set by those with the same names.
		var parameters = new Dictionary<string, GraphBuilder.Node>();
		foreach ( var parameter in inner.Parameters )
		{
			if ( !values.TryGetKind( parameter.Name, out var kind ) )
				continue;
			bool isOn = kind == GraphValueKind.Bool && values.TryGetBool( parameter.Name, out isOn ) && isOn;
			float number = kind == GraphValueKind.Float && values.TryGetFloat( parameter.Name, out number ) ? number : 0;
			string id = kind == GraphValueKind.Id && values.TryGetString( parameter.Name, out id ) ? id : "";
			Vector3 vector = kind == GraphValueKind.Vector && values.TryGetVector( parameter.Name, out vector ) ? vector : default;
			parameters[parameter.Name] = builder.AddControlParameter( parameter.Name, kind switch
			{
				GraphValueKind.Bool => GraphBuilder.NodeKind.Bool,
				GraphValueKind.Id => GraphBuilder.NodeKind.Id,
				GraphValueKind.Float => GraphBuilder.NodeKind.Float,
				GraphValueKind.Vector => GraphBuilder.NodeKind.Vector,
				_ => GraphBuilder.NodeKind.Target
			}, new() { Min = parameter.MinValue, Max = parameter.MaxValue, Options = parameter.Options, DefaultBool = isOn, DefaultFloat = number, DefaultID = id, DefaultVector = vector } );
		}

		var weight = builder.FloatParameter( Weight, 0, 1 );
		var aim = builder.FloatParameter( Aim, 0, 1 );
		var times = timeNames.Select( x => builder.FloatParameter( x, 0, 1 ) ).ToArray();
		var amounts = amountNames.Select( x => builder.FloatParameter( x, 0, 1 ) ).ToArray();

		var pose = Play( 0 );
		for ( int i = 1; i < clips.Length; i++ )
			pose = builder.Blend( pose, Play( i ), amounts[i] );
		GraphBuilder.Node Play( int which ) => builder.TimeControlledClip( clips[which], times[which], new() { SampleRootMotion = false } );

		// Hips are turned as bodies walk, which mustn't turn what they aim.
		// What they do by themselves can't be on top of anything, as that has their masks be mixed up while they go from
		// one thing to another.
		var layers = builder.Layers( builder.ReferencedGraph( inner ) );
		for ( int i = 0; i < MaskRepeats; i++ )
			layers.AddLayer( pose, new() { Weight = weight, BoneMask = builder.BoneMask( UpperBody ), BlendMode = GraphBuilder.LayerBlendMode.ModelSpaceRotationOnly, IgnoreEvents = true } );
		GraphBuilder.Node result = layers;
		if ( parameters.TryGetValue( AimPitch, out var pitch ) && parameters.TryGetValue( AimYaw, out var yaw ) )
		{
			result = builder.LookAt( result, builder.Clamp( pitch, -MaxPitch, MaxPitch ), builder.Clamp( yaw, -MaxYaw, MaxYaw ), new()
			{
				ReferenceBone = Root, Weight = aim, PitchLimit = MaxPitch, YawLimit = MaxYaw,
				Bones = [new( "spine_2", 1 ), new( "spine_1", 1 ), new( "spine_0", 1 )]
			} );
		}
		return builder.Create( result, $"creation_body_{inner.Name}" );
	}
}

/// <summary>
/// Plays a game's animations on a body that isn't from it, for as long as that holds a weapon.
/// </summary>
sealed class BodyAnimator
{
	/// <summary>How long it takes to go from anything to doing nothing.</summary>
	const float EndTime = 0.45f;

	/// <summary>How long it takes from one animation to the next, to raise a weapon, and to aim.</summary>
	const float BlendTime = 0.12f, RaiseTime = 0.25f, AimTime = 0.3f;

	/// <summary>How fast what's no longer done can go on until it's not seen anymore.</summary>
	const float MaxRate = 3;

	/// <summary>How much bodies aim while there's nothing to aim.</summary>
	const float IdleAim = 0.4f;

	/// <summary>
	/// What's held by those who stand like archers: with the left foot ahead, and hips turned to the right. Those of others
	/// are up to twice as far from where the chest is turned. Arms don't matter, as they're animated here. It's how the
	/// game's own stand with nearly everything else as well.
	/// </summary>
	public const string Stance = "rpg";
	const string HoldType = "holdtype";

	const string TurnSpeed = "move_rotationspeed";
	const float MaxTurnSpeed = 450, TurnDecay = 0.12f;

	// Where bodies look, from where they're turned.
	static readonly string[] lookYaws = ["aim_body_yaw", "aim_head_yaw"], lookDirections = ["aim_body", "aim_head", "aim_eyes"];

	readonly BodyMoves moves;
	readonly Graph graph, inner;
	readonly Model model;
	readonly BoneCollection.Bone hand, otherHand;
	readonly float[] amounts, cycles, rates;
	int current;
	float currentTime, weight, aim, turnSpeed;
	readonly bool hasStance;

	public SkinnedModelRenderer Body { get; }

	bool IsSet => Body.IsValid() && Body.SceneModel.IsValid() && Body.SceneModel.Animation.Graph == graph;

	/// <summary>Whether it's still what animates the body, and that's still the same.</summary>
	public bool IsActive => IsSet && Body.Model == model && Body.Animation.Graph == inner;

	/// <summary>How much of what the body does is animated by this, and not by what it does otherwise.</summary>
	public float Raised => BodyMoves.Ease( weight );

	BodyAnimator( BodyMoves moves, SkinnedModelRenderer body, Graph graph )
	{
		(this.moves, Body, this.graph) = (moves, body, graph);
		(model, inner) = (body.Model, body.Animation.Graph);
		hand = model.Bones.GetBone( moves.IsLeftHanded ? BodyRetarget.LeftHand : BodyRetarget.RightHand );
		otherHand = model.Bones.GetBone( moves.IsLeftHanded ? BodyRetarget.RightHand : BodyRetarget.LeftHand );
		int count = moves.Played.Length;
		(amounts, cycles, rates) = (new float[count], new float[count], new float[count]);
		hasStance = inner.Parameters.Any( x => x.Name == HoldType && x.Options.Contains( Stance ) );

		// The renderer's own is sent to others, who can't load what's only made here.
		Swap( graph, [] );
	}

	/// <summary>Start animating a body, or give null if it can't be.</summary>
	public static BodyAnimator Start( BodyMoves moves, SkinnedModelRenderer body ) =>
		moves?.GraphFor( body ) is { } graph ? new BodyAnimator( moves, body, graph ) : null;

	public void Stop()
	{
		if ( !IsSet )
			return;

		// What's from the model itself has to change along with that. What it holds next is up to others, who aren't
		// always there to say that it's nothing.
		var own = Body.Animation.Graph;
		Swap( own == Body.Model?.AnimationGraph ? null : own, hasStance ? [HoldType] : [] );
	}

	/// <summary>
	/// Change what animates the body. Its parameters all start over as that happens, but some are only ever set once.
	/// </summary>
	/// <param name="next">What animates it from now on, or null for what its model has.</param>
	/// <param name="except">The parameters that do start over.</param>
	void Swap( Graph next, string[] except )
	{
		var kept = new List<Action<GraphParameters>>();
		if ( Body.Animation.IsValid )
		{
			var values = Body.Animation.Parameters;
			foreach ( var name in inner.Parameters.Select( x => x.Name ).Except( except ) )
			{
				// Going by their kinds, as numbers can be had as bools too.
				if ( !values.TryGetKind( name, out var kind ) )
					continue;
				if ( kind == GraphValueKind.Bool && values.TryGetBool( name, out var isOn ) ) kept.Add( x => x.TrySet( name, isOn ) );
				else if ( kind == GraphValueKind.Float && values.TryGetFloat( name, out var number ) ) kept.Add( x => x.TrySet( name, number ) );
				else if ( kind == GraphValueKind.Id && values.TryGetString( name, out var id ) ) kept.Add( x => x.TrySet( name, id ) );
				else if ( kind == GraphValueKind.Vector && values.TryGetVector( name, out var vector ) ) kept.Add( x => x.TrySet( name, vector ) );
				else if ( kind == GraphValueKind.Target && values.TryGetTargetTransform( name, out var target ) ) kept.Add( x => x.TrySet( name, target ) );
			}
		}

		Body.SceneModel.Animation.Graph = next;
		foreach ( var set in kept )
			set( Body.Animation.Parameters );
	}

	/// <summary>
	/// Go over to playing something. If that's been played to its end, or is now played from its start, it's another one
	/// of the same that does so.
	/// </summary>
	/// <param name="clip">What to play.</param>
	/// <param name="time">How long it's been played for.</param>
	void Select( string clip, float time )
	{
		if ( moves.Played[current].Name == clip && (moves.Played[current].IsLooping || time >= currentTime) )
			return;

		int next = -1;
		for ( int i = 0; i < amounts.Length; i++ )
		{
			if ( moves.Played[i].Name == clip && (next < 0 || amounts[i] < amounts[next]) )
				next = i;
		}
		current = Math.Max( next, 0 );

		// What's covered can be there at once.
		for ( int i = current + 1; i < amounts.Length; i++ )
		{
			if ( amounts[i] >= 1 )
				amounts[current] = 1;
		}
	}

	/// <param name="clip">What it's doing, or null if that's nothing.</param>
	/// <param name="time">How long for, as it was animated.</param>
	/// <param name="isRaised">Whether it's ready to do something, and not at ease or busy otherwise.</param>
	public void Update( string clip, float time, bool isRaised )
	{
		if ( !Body.Animation.IsValid )
			return;

		var parameters = Body.Animation.Parameters;
		int last = current;
		Select( clip ?? moves.Played[0].Name, time );
		if ( current == last && Time.Delta > 0 && time >= currentTime )
			rates[current] = Math.Min( (time - currentTime) / Time.Delta, MaxRate );

		// What's given up halfway isn't seen to go on.
		if ( current == 0 && last != 0 && moves.Played[last].Name == moves.Timing?.DrawClip )
			rates[last] = 0;
		currentTime = time;

		// What's left behind goes on for as long as it's seen.
		for ( int i = 0; i < cycles.Length; i++ )
		{
			float duration = Math.Max( moves.Played[i].Duration, 0.01f );
			float cycle = i == current ? time / duration : cycles[i] + rates[i] * Time.Delta / duration;
			cycles[i] = moves.Played[i].IsLooping ? cycle % 1 : Math.Clamp( cycle, 0, 1 );
		}

		// Each covers those before it, which can be dropped once it does so completely.
		float step = Time.Delta / (current == 0 ? EndTime : BlendTime);
		for ( int i = 1; i < amounts.Length; i++ )
		{
			if ( i >= current )
				amounts[i] = Math.Clamp( amounts[i] + (i == current ? step : -step), 0, 1 );
			else if ( amounts[current] >= 1 )
				amounts[i] = 0;
		}
		isRaised |= clip is not null;
		weight = weight.Approach( isRaised ? 1 : 0, Time.Delta / RaiseTime );
		float wanted = current == 0 ? IdleAim : 1;
		aim = aim.Approach( wanted, Time.Delta / AimTime );

		if ( hasStance && isRaised )
			parameters.TrySet( HoldType, Stance );
		parameters.TrySet( BodyMoves.Weight, Raised );
		parameters.TrySet( BodyMoves.Aim, Raised * aim );
		for ( int i = 0; i < amounts.Length; i++ )
		{
			parameters.TrySet( moves.TimeOf( i ), cycles[i] );
			parameters.TrySet( moves.AmountOf( i ), BodyMoves.Ease( amounts[i] ) );
		}
	}

	/// <summary>
	/// How far something that's turned some way has to turn for the body to be able to aim, which is never to the left.
	/// </summary>
	/// <param name="current">Where it's turned.</param>
	/// <param name="yaw">Where it aims.</param>
	/// <param name="maxIdleTurn">How far to the right of it bodies aim while there's nothing to aim, in degrees.</param>
	public float FindTurn( float current, float yaw, float maxIdleTurn ) =>
		Math.Min( MathX.Lerp( Math.Clamp( maxIdleTurn, 0, 180 ), 0, BodyMoves.Ease( (aim - IdleAim) / (1 - IdleAim) ) ) - MathX.DeltaDegrees( yaw, current ), 0 );

	/// <summary>
	/// Have the body turn along with where it aims. Bows are drawn with the chest turned to the right already, so there's
	/// nothing left for it to turn any further that way.
	/// </summary>
	/// <param name="yaw">Where it aims.</param>
	/// <param name="maxIdleTurn">How far to the right of it bodies aim while there's nothing to aim, in degrees.</param>
	public void Follow( float yaw, float maxIdleTurn )
	{
		if ( !Body.Animation.IsValid || Time.Delta <= 0 )
			return;

		float turn = FindTurn( Body.WorldRotation.Yaw(), yaw, maxIdleTurn );
		var parameters = Body.Animation.Parameters;
		if ( turn < 0 )
		{
			Body.WorldRotation = Rotation.FromYaw( turn ) * Body.WorldRotation;

			// It has been told where to look already, from where it was turned until now.
			foreach ( var name in lookYaws )
			{
				if ( parameters.TryGetFloat( name, out var look ) )
					parameters.TrySet( name, MathX.DeltaDegrees( 0, look - turn ) );
			}
			foreach ( var name in lookDirections )
			{
				if ( parameters.TryGetVector( name, out var look ) )
					parameters.TrySet( name, Rotation.FromYaw( -turn ) * look );
			}
		}

		// Feet go along with how fast bodies turn, which is to the right for those that are positive.
		turnSpeed = Math.Max( turnSpeed * MathF.Exp( -Time.Delta / TurnDecay ), Math.Min( -turn / Time.Delta, MaxTurnSpeed ) );
		if ( turnSpeed > 1 && parameters.TryGetFloat( TurnSpeed, out var speed ) && speed < turnSpeed )
			parameters.TrySet( TurnSpeed, turnSpeed );
	}

	/// <summary>Where the weapon's bone is in the world and that of its arrow, if there's one, or null if that's not known.</summary>
	public (Transform Weapon, Transform? Arrow)? FindHeld()
	{
		if ( !IsActive || !Body.TryGetBoneTransform( hand, out var holding ) || !Body.TryGetBoneTransform( otherHand, out var other ) )
			return null;

		var weapon = holding.ToWorld( Blend( x => x.Weapon ) );
		if ( moves.Played[0].ArrowInHand is null )
			return (weapon, null);

		float contact = 0;
		for ( int i = 0; i < amounts.Length; i++ )
			contact = i == 0 ? moves.Played[0].ContactAt( cycles[0] ) : MathX.Lerp( contact, moves.Played[i].ContactAt( cycles[i] ), BodyMoves.Ease( amounts[i] ) );
		return (weapon, Mix( other.ToWorld( Blend( x => x.ArrowInHand ) ), weapon.ToWorld( Blend( x => x.ArrowOnWeapon ) ), contact ));
	}

	Transform Blend( Func<RetargetedClip, Transform[]> frames )
	{
		var result = RetargetedClip.Sample( frames( moves.Played[0] ), cycles[0] );
		for ( int i = 1; i < amounts.Length; i++ )
		{
			if ( amounts[i] > 0 )
				result = Mix( result, RetargetedClip.Sample( frames( moves.Played[i] ), cycles[i] ), BodyMoves.Ease( amounts[i] ) );
		}
		return result;
	}

	public static Transform Mix( Transform from, Transform to, float amount ) => new( Vector3.Lerp( from.Position, to.Position, amount ), Rotation.Slerp( from.Rotation, to.Rotation, amount ) );
}
