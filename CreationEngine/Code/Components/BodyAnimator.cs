using Sandbox.Animation;

namespace CreationEngine;

/// <summary>
/// A game's animations as they're played by a body that isn't from it, on top of whatever that does otherwise.
/// </summary>
sealed class BodyMoves
{
	public enum Pose { Idle, Draw, Hold, Release }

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
	public static string TimeOf( Pose pose ) => timeNames[(int)pose];
	public static string AmountOf( Pose pose ) => amountNames[(int)pose];
	static readonly string[] timeNames = Enum.GetNames<Pose>().Select( x => $"creation_{x}_time" ).ToArray();
	static readonly string[] amountNames = Enum.GetNames<Pose>().Select( x => $"creation_{x}_amount" ).ToArray();

	/// <summary>
	/// What's read of a game on another thread.
	/// </summary>
	sealed class Reading
	{
		public readonly RealTimeSince Started = 0;
		public RetargetedClip[] Poses;
		public RangedAttack Timing;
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
					(Poses, Timing) = (Retarget( source, bones ), source.Timing);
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

	public RetargetedClip[] Poses { get; }
	public RangedAttack Timing { get; }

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
			else if ( reading.Poses is not null )
				reading.Moves = new BodyMoves( reading, skeleton );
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

		var retarget = new BodyRetarget( source, bones );
		return
		[
			retarget.Retarget( source.Idle, _ => 0 ),
			retarget.Retarget( source.Draw, Drawing ),
			retarget.Retarget( source.Hold, _ => 1 ),
			retarget.Retarget( source.Release, Releasing )
		];
	}

	BodyMoves( Reading reading, Skeleton skeleton )
	{
		(Poses, Timing) = (reading.Poses, reading.Timing);
		clips = Poses.Select( ( pose, i ) =>
		{
			var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = pose.FrameRate };
			foreach ( var frame in pose.Frames )
				builder.AddFrame( frame );
			return builder.Create( $"creation_{(Pose)i}.anim" );
		} ).ToArray();
	}

	public static float Ease( float amount )
	{
		amount = Math.Clamp( amount, 0, 1 );
		return amount * amount * (3 - 2 * amount);
	}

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

		var pose = Play( Pose.Idle );
		foreach ( var next in new[] { Pose.Draw, Pose.Hold, Pose.Release } )
			pose = builder.Blend( pose, Play( next ), amounts[(int)next] );
		GraphBuilder.Node Play( Pose which ) => builder.TimeControlledClip( clips[(int)which], times[(int)which], new() { SampleRootMotion = false } );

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
	const string LeftHand = "hand_L", RightHand = "hand_R";

	/// <summary>How long it takes from one animation to the next, to raise a weapon, and to aim.</summary>
	const float BlendTime = 0.12f, RaiseTime = 0.25f, AimTime = 0.3f;

	/// <summary>How much bodies aim while there's nothing to aim.</summary>
	const float IdleAim = 0.4f;

	/// <summary>
	/// What's held by those who stand like archers: with the left foot ahead, and hips turned to the right. Those of others
	/// are up to twice as far from where the chest is turned. Arms don't matter, as they're animated here.
	/// </summary>
	const string Stance = "rpg", HoldType = "holdtype";

	const string TurnSpeed = "move_rotationspeed";
	const float MaxTurnSpeed = 450, TurnDecay = 0.12f;

	// Where bodies look, from where they're turned.
	static readonly string[] lookYaws = ["aim_body_yaw", "aim_head_yaw"], lookDirections = ["aim_body", "aim_head", "aim_eyes"];

	readonly BodyMoves moves;
	readonly Graph graph, inner;
	readonly Model model;
	readonly BoneCollection.Bone left, right;
	readonly float[] amounts = new float[Enum.GetValues<BodyMoves.Pose>().Length], cycles = new float[Enum.GetValues<BodyMoves.Pose>().Length];
	float weight, aim, turnSpeed;
	readonly bool hasStance;

	public SkinnedModelRenderer Body { get; }

	bool IsSet => Body.IsValid() && Body.SceneModel.IsValid() && Body.SceneModel.Animation.Graph == graph;

	/// <summary>Whether it's still what animates the body, and that's still the same.</summary>
	public bool IsActive => IsSet && Body.Model == model && Body.Animation.Graph == inner;

	BodyAnimator( BodyMoves moves, SkinnedModelRenderer body, Graph graph )
	{
		(this.moves, Body, this.graph) = (moves, body, graph);
		(model, inner) = (body.Model, body.Animation.Graph);
		left = model.Bones.GetBone( LeftHand );
		right = model.Bones.GetBone( RightHand );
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

	/// <param name="pose">What it's doing.</param>
	/// <param name="time">How long for, as it was animated.</param>
	public void Update( BodyMoves.Pose pose, float time )
	{
		if ( !Body.Animation.IsValid )
			return;

		var parameters = Body.Animation.Parameters;
		int current = (int)pose;
		float duration = Math.Max( moves.Poses[current].Duration, 0.01f );
		bool isLooping = pose is BodyMoves.Pose.Idle or BodyMoves.Pose.Hold;
		cycles[current] = isLooping ? time / duration % 1 : Math.Clamp( time / duration, 0, 1 );

		// Each covers those before it, which can be dropped once it does so completely.
		float step = Time.Delta / BlendTime;
		for ( int i = 1; i < amounts.Length; i++ )
		{
			if ( i >= current )
				amounts[i] = Math.Clamp( amounts[i] + (i == current ? step : -step), 0, 1 );
			else if ( amounts[current] >= 1 )
				amounts[i] = 0;
		}
		weight = Math.Min( weight + Time.Delta / RaiseTime, 1 );
		float wanted = pose == BodyMoves.Pose.Idle ? IdleAim : 1;
		aim = aim.Approach( wanted, Time.Delta / AimTime );

		if ( hasStance )
			parameters.TrySet( HoldType, Stance );
		parameters.TrySet( BodyMoves.Weight, BodyMoves.Ease( weight ) );
		parameters.TrySet( BodyMoves.Aim, BodyMoves.Ease( weight ) * aim );
		for ( int i = 0; i < amounts.Length; i++ )
		{
			parameters.TrySet( BodyMoves.TimeOf( (BodyMoves.Pose)i ), cycles[i] );
			parameters.TrySet( BodyMoves.AmountOf( (BodyMoves.Pose)i ), BodyMoves.Ease( amounts[i] ) );
		}
	}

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

		float ahead = MathX.DeltaDegrees( yaw, Body.WorldRotation.Yaw() );
		float turn = Math.Min( MathX.Lerp( Math.Clamp( maxIdleTurn, 0, 180 ), 0, BodyMoves.Ease( (aim - IdleAim) / (1 - IdleAim) ) ) - ahead, 0 );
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

	/// <summary>Where the bow's bone and the arrow's bone are in the world, or null if that's not known.</summary>
	public (Transform Bow, Transform Arrow)? FindHeld()
	{
		if ( !IsActive || !Body.TryGetBoneTransform( left, out var leftHand ) || !Body.TryGetBoneTransform( right, out var rightHand ) )
			return null;

		var bow = leftHand.ToWorld( Blend( x => x.Bow ) );
		float contact = 0;
		for ( int i = 0; i < amounts.Length; i++ )
			contact = i == 0 ? moves.Poses[0].ContactAt( cycles[0] ) : MathX.Lerp( contact, moves.Poses[i].ContactAt( cycles[i] ), BodyMoves.Ease( amounts[i] ) );
		var arrow = Mix( rightHand.ToWorld( Blend( x => x.ArrowInHand ) ), bow.ToWorld( Blend( x => x.ArrowOnBow ) ), contact );
		return (bow, arrow);
	}

	Transform Blend( Func<RetargetedClip, Transform[]> frames )
	{
		var result = RetargetedClip.Sample( frames( moves.Poses[0] ), cycles[0] );
		for ( int i = 1; i < amounts.Length; i++ )
		{
			if ( amounts[i] > 0 )
				result = Mix( result, RetargetedClip.Sample( frames( moves.Poses[i] ), cycles[i] ), BodyMoves.Ease( amounts[i] ) );
		}
		return result;
	}

	static Transform Mix( Transform from, Transform to, float amount ) => new( Vector3.Lerp( from.Position, to.Position, amount ), Rotation.Slerp( from.Rotation, to.Rotation, amount ) );
}
