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

	const string AimPitch = "aim_body_pitch";
	public const string AimYaw = "aim_body_yaw";
	const float MaxPitch = 60, MaxYaw = 60;

	public const string Weight = "creation_weight", Aim = "creation_aim";
	public static string TimeOf( Pose pose ) => timeNames[(int)pose];
	public static string AmountOf( Pose pose ) => amountNames[(int)pose];
	static readonly string[] timeNames = Enum.GetNames<Pose>().Select( x => $"creation_{x}_time" ).ToArray();
	static readonly string[] amountNames = Enum.GetNames<Pose>().Select( x => $"creation_{x}_amount" ).ToArray();

	// What it takes to make them is only done once for each.
	static readonly Dictionary<string, BodyMoves> found = [];

	readonly Dictionary<Graph, Graph> graphs = [];
	readonly Clip[] clips;

	public RetargetedClip[] Poses { get; }
	public RangedAttack Timing { get; }

	/// <summary>The animations of a game for a kind of weapon, or null if there are none.</summary>
	public static BodyMoves Find( string mount, string style )
	{
		if ( string.IsNullOrEmpty( mount ) || string.IsNullOrEmpty( style ) || Sandbox.Mounting.Directory.Get( mount ) is not CreationMount { IsMounted: true } host )
			return null;

		var key = $"{mount}/{style}";
		if ( found.TryGetValue( key, out var moves ) && (moves is null || moves.clips.All( x => x.IsValid() )) )
			return moves;
		return found[key] = host.ReadBody( style ) is { } source ? Create( source ) : null;
	}

	/// <summary>Forget about what's from a game that's no longer there. Bodies that still use it keep it.</summary>
	public static void Forget( string mount )
	{
		foreach ( var key in found.Keys.Where( x => x.StartsWith( $"{mount}/" ) ).ToArray() )
			found.Remove( key );
	}

	static BodyMoves Create( BodySource source )
	{
		var skeleton = Sandbox.Animation.Skeleton.Load( Skeleton );
		return skeleton.IsValid() && BodyRetarget.Supports( skeleton.Bones.Select( x => x.Name ) ) ? new BodyMoves( source, skeleton ) : null;
	}

	BodyMoves( BodySource source, Skeleton skeleton )
	{
		// The right hand is on the string from when the arrow is, until it's let go.
		const float LetGo = 0.2f;
		Timing = source.Timing;
		float Drawing( float time ) => Ease( (time - Timing.AttachTime) / Math.Max( Timing.NockTime - Timing.AttachTime, 0.01f ) );
		float Releasing( float time ) => Ease( 1 - (time - Timing.ReleaseTime) / LetGo );

		var retarget = new BodyRetarget( source, skeleton.Bones.Select( x => new BodyBone( x.Name, x.ParentIndex, x.Transform ) ).ToArray() );
		Poses =
		[
			retarget.Retarget( source.Idle, _ => 0 ),
			retarget.Retarget( source.Draw, Drawing ),
			retarget.Retarget( source.Hold, _ => 1 ),
			retarget.Retarget( source.Release, Releasing )
		];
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
			graph = Build( inner, body.Animation.Parameters );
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

	/// <summary>How far to the right of it bodies aim while there's nothing to aim, which is as far as they do by themselves.</summary>
	const float MaxIdleTurn = 45;
	const float MaxTurnSpeed = 450, TurnDecay = 0.12f;

	readonly BodyMoves moves;
	readonly Graph graph;
	readonly BoneCollection.Bone left, right;
	readonly List<Action<GraphParameters>> restore = [];
	readonly float[] amounts = new float[Enum.GetValues<BodyMoves.Pose>().Length], cycles = new float[Enum.GetValues<BodyMoves.Pose>().Length];
	float weight, aim, turnSpeed;
	readonly bool hasStance;
	bool isRestored;

	public SkinnedModelRenderer Body { get; }

	/// <summary>The bone that what's held goes along with.</summary>
	public static string HandBone => LeftHand;

	/// <summary>Whether it's still what animates the body.</summary>
	public bool IsActive => Body.IsValid() && Body.SceneModel.IsValid() && Body.SceneModel.Animation.Graph == graph;

	BodyAnimator( BodyMoves moves, SkinnedModelRenderer body, Graph graph )
	{
		(this.moves, Body, this.graph) = (moves, body, graph);
		left = body.Model.Bones.GetBone( LeftHand );
		right = body.Model.Bones.GetBone( RightHand );
		hasStance = body.Animation.Graph.Parameters.Any( x => x.Name == HoldType && x.Options.Contains( Stance ) );

		// Some are only set once.
		var values = body.Animation.Parameters;
		foreach ( var name in body.Animation.Graph.Parameters.Select( x => x.Name ) )
		{
			if ( values.TryGetBool( name, out var isOn ) ) restore.Add( x => x.TrySet( name, isOn ) );
			else if ( values.TryGetFloat( name, out var number ) ) restore.Add( x => x.TrySet( name, number ) );
			else if ( values.TryGetString( name, out var id ) ) restore.Add( x => x.TrySet( name, id ) );
			else if ( values.TryGetVector( name, out var vector ) ) restore.Add( x => x.TrySet( name, vector ) );
		}
		// The renderer's own is sent to others, who can't load what's only made here.
		body.SceneModel.Animation.Graph = graph;
	}

	/// <summary>Start animating a body, or give null if it can't be.</summary>
	public static BodyAnimator Start( BodyMoves moves, SkinnedModelRenderer body ) =>
		moves?.GraphFor( body ) is { } graph ? new BodyAnimator( moves, body, graph ) : null;

	public void Stop()
	{
		if ( IsActive )
			Body.SceneModel.Animation.Graph = Body.Animation.Graph;
	}

	/// <param name="pose">What it's doing.</param>
	/// <param name="time">How long for, as it was animated.</param>
	public void Update( BodyMoves.Pose pose, float time )
	{
		if ( !Body.Animation.IsValid )
			return;

		var parameters = Body.Animation.Parameters;
		if ( !isRestored )
		{
			isRestored = true;
			foreach ( var set in restore )
				set( parameters );
		}

		int current = (int)pose;
		float duration = Math.Max( moves.Poses[current].Duration, 0.01f );
		bool isLooping = pose is BodyMoves.Pose.Idle or BodyMoves.Pose.Hold;
		cycles[current] = isLooping ? time / duration % 1 : Math.Clamp( time / duration, 0, 1 );
		if ( pose != BodyMoves.Pose.Idle )
			cycles[(int)BodyMoves.Pose.Idle] = 0;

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
	public void Follow( float yaw )
	{
		if ( !Body.Animation.IsValid || Time.Delta <= 0 )
			return;

		float ahead = MathX.DeltaDegrees( yaw, Body.WorldRotation.Yaw() );
		float turn = Math.Min( MathX.Lerp( MaxIdleTurn, 0, BodyMoves.Ease( (aim - IdleAim) / (1 - IdleAim) ) ) - ahead, 0 );
		var parameters = Body.Animation.Parameters;
		if ( turn < 0 )
		{
			Body.WorldRotation = Rotation.FromYaw( turn ) * Body.WorldRotation;
			if ( parameters.TryGetFloat( BodyMoves.AimYaw, out var aimed ) )
				parameters.TrySet( BodyMoves.AimYaw, aimed - turn );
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
