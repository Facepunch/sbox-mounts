using System;
using System.Runtime.CompilerServices;
using Sandbox.Animation;

namespace Respawn;

/// <summary>Fits a mounted weapon skeleton to the replacement arms and bakes its animation clips.</summary>
internal sealed class ViewModelHandRig
{
	internal Model SourceModel { get; }
	internal Skeleton Skeleton { get; }
	internal Dictionary<string, string> GripHands { get; } = new();

	struct Joint
	{
		public Transform BindLocal;
		public bool IsFinger;
		public bool Supported;
		public bool HasContact;
		public int AimChild;
		public float FingerScale;
		public (int End, int Hand) Arm;
		public int Source;
		public int Parent;
		public Rotation Axis;
		public Transform? Grip;
		public Transform? PalmOffset;
		public int Anchor;
		public (int Lower, int Hand, float Weight) Twist;
	}

	readonly bool _mirrored;
	readonly bool _separateArms;
	readonly Transform[] _sourcePose;
	readonly Joint[] _joints;
	readonly int[] _armBones;
	int[] _gripTracks;
	readonly Transform[] _pose;
	readonly Transform?[] _mapped;

	static readonly ConditionalWeakTable<Model, ViewModelHandRig> Rigs = new();
	readonly (Model Arms, Model Reference, Model WristReference, bool Mirrored, bool SeparateArms) _configuration;
	readonly Dictionary<(Clip Source, Clip Base), Clip> _clips = new();

	internal static ViewModelHandRig Get( Model model, Model arms, Model reference, Model wristReference, bool mirrored, bool separateArms )
	{
		if ( Rigs.TryGetValue( model, out var rig ) && rig._configuration == (arms, reference, wristReference, mirrored, separateArms) )
			return rig;

		rig = new( model, arms, reference, wristReference, mirrored, separateArms );
		Rigs.AddOrUpdate( model, rig );
		return rig;
	}

	ViewModelHandRig( Model model, Model arms, Model reference, Model wristReference, bool mirrored, bool separateArms )
	{
		_configuration = (arms, reference, wristReference, mirrored, separateArms);
		SourceModel = model;
		_mirrored = mirrored;
		_separateArms = separateArms;
		_sourcePose = new Transform[model.BoneCount];
		var bones = arms.Bones.AllBones;
		_joints = new Joint[bones.Count];
		_pose = new Transform[bones.Count];
		_mapped = new Transform?[bones.Count];
		var mesh = new HandPose.HandMesh( model );
		var referenceMesh = new HandPose.HandMesh( reference );
		var wristMesh = new HandPose.HandMesh( wristReference );
		(int Anchor, Transform? Hand, Transform? Forearm) ResolveArm( bool left )
		{
			var side = left ? "L" : "R";
			var hand = FindSourceBone( $"ValveBiped.Bip01_{side}_Hand" );
			if ( hand < 0 ) hand = FindExactSourceBone( left ? "def_l_wrist" : "def_r_wrist" );
			if ( hand >= 0 ) return (hand, null, null);
			var recovered = HandPose.RecoverHand( mesh, wristMesh, left );
			return recovered.HasValue
				? (FindAnchor( recovered.Value, wristReference, side ), recovered, HandPose.RecoverForearm( mesh, wristMesh, left ))
				: (-1, null, null);
		}
		var leftArm = ResolveArm( true );
		var rightArm = ResolveArm( false );
		for ( var i = 0; i < bones.Count; i++ )
		{
			ref var joint = ref _joints[i];
			var bone = bones[i];
			joint.IsFinger = bone.Name.StartsWith( "finger_" );
			joint.AimChild = joint.IsFinger && bone.HasChildren ? bone.Children[0].Index : -1;
			joint.Supported = (!bone.Name.Contains( "_L" ) || leftArm.Anchor >= 0) && (!bone.Name.Contains( "_R" ) || rightArm.Anchor >= 0);
			joint.Arm = (-1, -1);
			if ( bone.Name.StartsWith( "arm_" ) && !bone.Name.Contains( "twist" ) )
			{
				var side = bone.Name.EndsWith( "_L" ) ? "L" : "R";
				joint.Arm = (arms.Bones.GetBone( bone.Name.StartsWith( "arm_upper" ) ? $"arm_lower_{side}" : $"hand_{side}" ).Index,
					arms.Bones.GetBone( $"hand_{side}" ).Index);
			}
			joint.Twist = (-1, -1, 0);
			if ( bone.Name.Contains( "_twist" ) )
			{
				var side = bone.Name.Contains( "_L_" ) ? "L" : "R";
				joint.Twist = (arms.Bones.GetBone( $"arm_lower_{side}" ).Index,
					arms.Bones.GetBone( $"hand_{side}" ).Index, (bone.Name[^1] - '0') / 3f);
			}
			joint.Parent = bone.Parent?.Index ?? -1;
			joint.BindLocal = bone.Parent is null ? bone.LocalTransform : bone.Parent.LocalTransform.ToLocal( bone.LocalTransform );
			var sourceName = SourceBone( bone.Name );
			joint.Source = FindSourceBone( sourceName );
			if ( joint.Source < 0 && ApexBone( bone.Name ) is { } apexName )
				joint.Source = FindExactSourceBone( apexName );
			joint.HasContact = joint.Source >= 0;
			var arm = bone.Name.EndsWith( "_L" ) ? leftArm : rightArm;
			var recovered = arm.Hand;
			if ( bone.Name.StartsWith( "arm_" ) || bone.Name.StartsWith( "clavicle_" ) )
				recovered = arm.Forearm ?? arm.Hand;
			joint.Anchor = arm.Anchor;
			var roll = bone.Name.EndsWith( "_L" ) ? 90 : -90;
			// Thumbs flex around the opposite axis to the other fingers.
			if ( bone.Name.StartsWith( "finger_thumb_" ) ) roll = -roll;
			joint.Axis = Rotation.FromRoll( roll );
			if ( sourceName is not null && joint.Source < 0 && joint.Anchor >= 0 )
			{
				var jointReference = wristReference;
				if ( joint.IsFinger && HandPose.RecoverJoint( mesh, referenceMesh, sourceName ) is { } recoveredJoint )
				{
					recovered = recoveredJoint;
					jointReference = reference;
					joint.HasContact = true;
				}
				var referenceBone = jointReference.Bones.GetBone( sourceName );
				if ( referenceBone is not null && recovered.HasValue )
					joint.Grip = SourceBind( joint.Anchor ).ToLocal( recovered.Value.ToWorld( referenceBone.LocalTransform ) );
			}
		}
		_armBones = bones.Where( b => _joints[b.Index].Arm.End >= 0 ).Select( b => b.Index ).ToArray();
		if ( separateArms ) FitFingerLengths();
		FitRigAxes( arms );
		// Finger roots describe the palm's actual contact frame. Fit once in
		// model space, then carry that correction with the animated source wrist.
		foreach ( var side in new[] { "L", "R" } )
		{
			var hand = arms.Bones.GetBone( $"hand_{side}" );
			Transform? Contact( int index ) => _joints[index].Source >= 0 ? SourceBind( _joints[index].Source )
				: _joints[index].Anchor >= 0 && _joints[index].Grip.HasValue ? SourceBind( _joints[index].Anchor ).ToWorld( _joints[index].Grip.Value ) : null;
			if ( Contact( hand.Index ) is not { } wrist ) continue;
			var roots = bones.Where( bone => bone.Name.StartsWith( "finger_" ) && bone.Name.EndsWith( $"_0_{side}" )
				&& _joints[bone.Index].HasContact && Contact( bone.Index ).HasValue ).ToArray();
			var fit = HandPose.FitPalm( roots.Select( bone => bone.LocalTransform.Position ).ToArray(),
				roots.Select( bone => Contact( bone.Index ).Value.Position ).ToArray() );
			if ( fit.HasValue )
				_joints[hand.Index].PalmOffset = wrist.WithRotation( wrist.Rotation * _joints[hand.Index].Axis ).ToLocal( fit.Value.ToWorld( hand.LocalTransform ) );
		}
		var skeleton = new SkeletonBuilder();
		foreach ( var bone in bones ) skeleton.AddBone( bone.Name, _joints[bone.Index].BindLocal, bone.Parent?.Name );
		AddGripTargets( skeleton, arms );
		Skeleton = skeleton.Create();
	}

	static string SourceBone( string name )
	{
		var side = name.EndsWith( "_L" ) ? "L" : name.EndsWith( "_R" ) ? "R" : null;
		if ( side is null ) return null;
		var part = name[..^2] switch { "clavicle" => "Clavicle", "arm_upper" => "UpperArm", "arm_lower" => "Forearm", "hand" => "Hand", _ => null };
		if ( part is not null ) return $"ValveBiped.Bip01_{side}_{part}";
		if ( name.Split( '_' ) is not ["finger", var finger, "0" or "1" or "2", _] ) return null;
		var digit = Array.IndexOf( Digits, finger );
		if ( digit < 0 ) return null;
		var segment = name[^3];
		return $"ValveBiped.Bip01_{side}_Finger{digit}{(segment == '0' ? "" : segment.ToString())}";
	}

	static string ApexBone( string name )
	{
		var side = name.EndsWith( "_L" ) ? "l" : name.EndsWith( "_R" ) ? "r" : null;
		if ( side is null ) return null;
		var part = name[..^2] switch
		{
			"clavicle" => "clav",
			"arm_upper" => "shoulder",
			"arm_lower" => "elbow",
			"hand" => "wrist",
			_ => null,
		};
		if ( part is not null ) return $"def_{side}_{part}";
		if ( name.Split( '_' ) is not ["finger", var finger, "0" or "1" or "2", _] ) return null;
		var apexDigit = finger switch
		{
			"thumb" => "Thumb",
			"index" => "Index",
			"middle" => "Mid",
			"ring" => "Ring",
			"pinky" => "Pinky",
			_ => null,
		};
		if ( apexDigit is null ) return null;
		var apexSeg = name[^3] switch { '0' => "A", '1' => "B", _ => "C" };
		return $"def_{side}_fin{apexDigit}{apexSeg}";
	}

	int FindExactSourceBone( string name ) =>
		string.IsNullOrEmpty( name ) ? -1 : SourceModel.Bones.GetBone( name )?.Index ?? -1;

	int FindSourceBone( string name )
	{
		if ( name is null ) return -1;
		// Exporters retain different scene namespaces around the same humanoid rig.
		var canonical = name[(name.LastIndexOf( '.' ) + 1)..];
		var bone = SourceModel.Bones.AllBones.FirstOrDefault( b => b.Name == canonical || b.Name.EndsWith( "." + canonical ) );
		if ( bone is not null ) return bone.Index;
		var alias = RigBone( canonical, _mirrored );
		return alias is null ? -1 : SourceModel.Bones.AllBones.FirstOrDefault( b => Normalized( b.Name ) == alias )?.Index ?? -1;
	}

	static readonly string[] Digits = ["thumb", "index", "middle", "ring", "pinky"];

	static string Normalized( string name ) => name[(name.LastIndexOf( '.' ) + 1)..].Replace( "_", "" ).ToLowerInvariant();

	/// <summary>
	/// A Bip01 part's name on Counter-Strike: Source's v_weapon rig, normalized ("Left_Index02" and
	/// "Left_Thumb_02" alike). It has forearms and hands but no upper arms. Mirrored, the other side's.
	/// </summary>
	static string RigBone( string bip01, bool mirrored )
	{
		var parts = bip01.Split( '_' );
		if ( parts.Length != 3 || parts[0] != "Bip01" ) return null;
		var side = (parts[1] == "L") != mirrored ? "left" : "right";
		if ( parts[2] == "Hand" ) return side + "hand";
		if ( parts[2] == "Forearm" ) return side + "arm";
		if ( !parts[2].StartsWith( "Finger" ) || parts[2].Length < 7 ) return null;
		var digit = parts[2][6] - '0';
		var joint = parts[2].Length > 7 ? parts[2][7] - '0' : 0;
		return digit is >= 0 and < 5 ? $"{side}{Digits[digit]}0{joint + 1}" : null;
	}

	/// <summary>A source bone's bind pose in model space, mirrored with the viewmodel.</summary>
	Transform SourceBind( int index )
	{
		var bind = SourceModel.Bones.AllBones[index].LocalTransform;
		return _mirrored ? Mirror( bind ) : bind;
	}

	/// <summary>Reflects a model space transform across the viewmodel's forward-up plane, as a proper rotation.</summary>
	static Transform Mirror( Transform t ) => new( t.Position * new Vector3( 1, -1, 1 ), new Rotation( -t.Rotation.x, t.Rotation.y, -t.Rotation.z, t.Rotation.w ), t.Scale );

	// Separate arm skins share the weapon's finger skeleton. Match its proportions so
	// the fingertips stay on the grip. The mesh past the last knuckle follows the last segment.
	void FitFingerLengths()
	{
		foreach ( ref var joint in _joints.AsSpan() )
		{
			if ( !joint.IsFinger || joint.Source < 0 ) continue;
			if ( joint.AimChild < 0 )
			{
				if ( joint.Parent >= 0 ) joint.FingerScale = _joints[joint.Parent].FingerScale;
				continue;
			}
			ref readonly var child = ref _joints[joint.AimChild];
			var length = child.BindLocal.Position.Length;
			if ( child.Source >= 0 && length > 0.0001f )
				joint.FingerScale = SourceBind( joint.Source ).Position.Distance( SourceBind( child.Source ).Position ) / length;
		}
	}

	/// <summary>Aligns the source and target bind frames using the palm and joint directions.</summary>
	void FitRigAxes( Model arms )
	{
		var bones = arms.Bones.AllBones;
		int Bone( string name ) => arms.Bones.GetBone( name )?.Index ?? -1;
		int Mapped( int target ) => target >= 0 ? _joints[target].Source : -1;
		Rotation? Frame( int index, int? next, int parent, int hand, int index0, int middle0, int pinky0, bool transverse, Func<int, Transform> at )
		{
			if ( index < 0 || next < 0 || hand < 0 || index0 < 0 || middle0 < 0 || pinky0 < 0 ) return null;
			var pose = at( index );
			var direction = next.HasValue ? at( next.Value ).Position - pose.Position : pose.Rotation.Forward;
			// Mirrored right-side skeletons (such as Respawn Maya def_r_* joints) orient -X distally along the finger.
			// Ensure terminal phalanges always point outward from their parent knuckle rather than backwards into it.
			if ( !next.HasValue && parent >= 0 && direction.Dot( pose.Position - at( parent ).Position ) < 0 )
				direction = -direction;
			var across = at( index0 ).Position - at( pinky0 ).Position;
			// Curled fingers can point along the palm normal, which makes it unreliable for roll.
			var roll = transverse ? across : across.Cross( at( middle0 ).Position - at( hand ).Position );
			if ( direction.LengthSquared < 0.0001f || roll.LengthSquared < 0.0001f ) return null;
			return Rotation.LookAt( direction.Normal, roll.Normal );
		}
		for ( var i = 0; i < bones.Count; i++ )
		{
			ref var joint = ref _joints[i];
			var name = bones[i].Name;
			if ( joint.Source < 0 ) continue;
			var side = name[^1];
			int? next;
			var transverse = false;
			if ( joint.Arm.End >= 0 ) next = joint.Arm.End;
			else if ( name.StartsWith( "clavicle_" ) ) next = Bone( $"arm_upper_{side}" );
			else if ( name.StartsWith( "hand_" ) ) next = Bone( $"finger_middle_0_{side}" );
			else if ( name.StartsWith( "finger_" ) && !name.Contains( "_meta_" ) )
			{
				var segment = name[^3] - '0';
				var stem = name[..^4];
				next = segment < 2 ? Bone( $"{stem}_{segment + 1}_{side}" ) : null;
				transverse = !name.StartsWith( "finger_thumb_" );
			}
			else continue;
			int hand = Bone( $"hand_{side}" ), index0 = Bone( $"finger_index_0_{side}" ), middle0 = Bone( $"finger_middle_0_{side}" ), pinky0 = Bone( $"finger_pinky_0_{side}" );
			var targetParent = joint.Parent;
			var sourceParent = targetParent >= 0 ? Mapped( targetParent ) : -1;
			var target = Frame( i, next, targetParent, hand, index0, middle0, pinky0, transverse, b => bones[b].LocalTransform );
			var source = Frame( joint.Source, next.HasValue ? Mapped( next.Value ) : null, sourceParent, Mapped( hand ), Mapped( index0 ), Mapped( middle0 ), Mapped( pinky0 ), transverse, SourceBind );
			if ( target is null || source is null ) continue;
			joint.Axis = SourceBind( joint.Source ).Rotation.Inverse * source.Value * target.Value.Inverse * bones[i].LocalTransform.Rotation;
		}
	}

	// Keep each authored IK target in its weapon-relative space as the aim layers blend.
	void AddGripTargets( SkeletonBuilder skeleton, Model arms )
	{
		var tracks = new HashSet<BoneCollection.Bone>();
		var sequences = ModelSequences.Of( SourceModel ).All;
		var grips = sequences.SelectMany( s => s.IkTargets ?? [] ).DistinctBy( t => (t.Bone, t.TargetBone) );
		foreach ( var grip in grips )
		{
			var source = SourceModel.Bones.GetBone( grip.Bone );
			var hand = source is null ? -1 : Array.FindIndex( _joints, j => j.Source == source.Index );
			var target = SourceModel.Bones.GetBone( grip.TargetBone );
			if ( target is null || hand < 0 || !arms.Bones.AllBones[hand].Name.StartsWith( "hand_" ) ) continue;
			GripHands[grip.Bone] = arms.Bones.AllBones[hand].Name;
			for ( var bone = source; bone is not null; bone = bone.Parent ) tracks.Add( bone );
			for ( var bone = target; bone is not null; bone = bone.Parent ) tracks.Add( bone );
		}
		var ordered = tracks.OrderBy( b => b.Index ).ToArray();
		// The copied Source tracks follow the replacement skeleton's own bones.
		_gripTracks = new int[SourceModel.BoneCount];
		var next = arms.BoneCount;
		foreach ( var bone in ordered )
		{
			_gripTracks[bone.Index] = next++;
			var local = bone.Parent is null ? bone.LocalTransform : bone.Parent.LocalTransform.ToLocal( bone.LocalTransform );
			skeleton.AddBone( bone.Name, _mirrored ? Mirror( local ) : local, bone.Parent?.Name );
		}
		if ( ordered.Length > 0 ) SkeletonLoader.AddActionGripMasks( skeleton, arms.Bones.AllBones.Select( b => b.Name ).Concat( ordered.Select( b => b.Name ) ), sequences );
		foreach ( var (target, name) in GripHands )
		{
			var i = arms.Bones.GetBone( name ).Index;
			var offset = new Transform( Vector3.Zero, _joints[i].Axis ).ToWorld( _joints[i].PalmOffset ?? Transform.Zero );
			skeleton.AddBone( target + "_grip", offset, target );
		}
	}

	// Retarget before the viewmodel lens stretches the rendered pose.
	internal Clip Retarget( Clip source, Clip baseClip )
	{
		// Fitting the elbow and wrist between keys is nonlinear. Keep every authored key and sample
		// the grip between them so fast swings stay attached when AG2 interpolates the fitted arm.
		if ( _clips.TryGetValue( (source, baseClip), out var cached ) ) return cached;
		var sourceFrames = source.FrameCount;
		var rate = sourceFrames == 1 ? 1 : source.FrameRate;
		var additive = source.IsAdditive;
		var subdivisions = sourceFrames == 1 ? 1 : Math.Max( 1, (int)MathF.Ceiling( 60 / rate ) );
		var frameCount = (sourceFrames - 1) * subdivisions + 1;
		var builder = new ClipBuilder { Skeleton = Skeleton, FrameRate = rate * subdivisions, IsAdditive = additive };
		var target = new Transform[Skeleton.Bones.Count];
		var bones = source.Skeleton.Bones;
		var indices = bones.Select( bone => SourceModel.Bones.GetBone( bone.Name )?.Index ?? -1 ).ToArray();
		var sourcePose = new Transform[bones.Count];
		for ( var i = _pose.Length; i < target.Length; i++ )
			target[i] = additive ? new Transform( Vector3.Zero, Rotation.Identity, Vector3.Zero ) : Skeleton.Bones[i].LocalTransform;
		foreach ( var bone in SourceModel.Bones.AllBones ) _sourcePose[bone.Index] = SourceBind( bone.Index );
		Transform ParentLocal( int i )
		{
			var parent = _joints[i].Parent;
			if ( parent < 0 ) return _pose[i];
			return _joints[parent].Supported ? _pose[parent].ToLocal( _pose[i] ) : _joints[i].BindLocal;
		}
		void SetSourcePose( Skeleton.Bone bone, Transform local )
		{
			var pose = bone.ParentIndex < 0 ? local : sourcePose[bone.ParentIndex].ToWorld( local );
			sourcePose[bone.Index] = pose;
			if ( indices[bone.Index] >= 0 ) _sourcePose[indices[bone.Index]] = _mirrored ? Mirror( pose ) : pose;
		}

		// A delta must be measured against the same fitted grip as the animation.
		Transform[] reference = null;
		var baseLocals = additive ? new Transform[bones.Count] : null;
		if ( additive )
		{
			// Action deltas are authored against the weapon idle. Fit that pose before measuring
			// the human hand's delta, so the reload follows the same arc as the weapon hand.
			foreach ( var bone in bones )
			{
				var local = baseLocals[bone.Index] = baseClip?.GetLocalTransform( 0, bone.Index ) ?? bone.LocalTransform;
				SetSourcePose( bone, local );
			}
			RetargetPose();
			reference = Enumerable.Range( 0, _pose.Length ).Select( ParentLocal ).ToArray();
		}
		for ( var frame = 0; frame < frameCount; frame++ )
		{
			var cycle = frame / (float)Math.Max( 1, frameCount - 1 );
			foreach ( var bone in bones )
			{
				var local = source.GetLocalTransform( cycle, bone.Index );
				var modelIndex = indices[bone.Index];
				if ( modelIndex >= 0 && _gripTracks[modelIndex] is > 0 and var track )
					target[track] = _mirrored ? Mirror( local ) : local;
				if ( additive )
				{
					var bind = baseLocals[bone.Index];
					local = new Transform( bind.Position + local.Position, bind.Rotation * local.Rotation, bind.Scale + local.Scale );
				}
				SetSourcePose( bone, local );
			}
			RetargetPose();
			for ( var i = 0; i < _pose.Length; i++ )
			{
				var local = ParentLocal( i );
				target[i] = reference is null ? local : new Transform( local.Position - reference[i].Position,
					reference[i].Rotation.Inverse * local.Rotation, local.Scale - reference[i].Scale );
			}
			builder.AddFrame( target );
		}
		return _clips[(source, baseClip)] = builder.Create();
	}

	int FindAnchor( Transform recovered, Model reference, string side )
	{
		var hand = recovered.PointToWorld( reference.Bones.GetBone( $"ValveBiped.Bip01_{side}_Hand" ).LocalTransform.Position );
		// Collapsed hands move with the nearby weapon/handle control. Humanoid
		// bones belong to the other, still articulated hand and are not anchors.
		return SourceModel.Bones.AllBones.Where( b => !b.Name.Contains( "Bip01" ) )
			.OrderBy( b => b.LocalTransform.Position.DistanceSquared( hand ) ).FirstOrDefault()?.Index ?? -1;
	}

	void RetargetPose()
	{
		for ( var i = 0; i < _pose.Length; i++ )
		{
			ref readonly var joint = ref _joints[i];
			Transform? mapped = joint.Source >= 0 ? _sourcePose[joint.Source]
				: joint.Anchor >= 0 && joint.Grip.HasValue ? _sourcePose[joint.Anchor].ToWorld( joint.Grip.Value ) : null;
			_mapped[i] = mapped.HasValue ? mapped.Value.WithRotation( mapped.Value.Rotation * joint.Axis ) : null;
			if ( joint.PalmOffset is { } palm && _mapped[i] is { } wrist ) _mapped[i] = wrist.ToWorld( palm ).WithScale( wrist.Scale );
		}
		// A rig without upper arms (Counter-Strike: Source's) still drives our elbow: continue the forearm's line back.
		foreach ( var i in _armBones )
		{
			var (lower, hand) = _joints[i].Arm;
			if ( lower == hand || _mapped[i] is not null || _mapped[lower] is not { } elbow || _mapped[hand] is not { } wristPose ) continue;
			var back = (elbow.Position - wristPose.Position).Normal;
			_mapped[i] = elbow.WithPosition( elbow.Position + back * _joints[lower].BindLocal.Position.Length );
		}
		// Source viewmodels use exaggerated elbow poses for their own low-poly arms.
		// Keep the weapon's hand contact, but relax extreme wrist bends on our arms.
		foreach ( var i in _armBones )
		{
			var arm = _joints[i].Arm;
			if ( arm.End != arm.Hand || _mapped[i] is not { } elbow || _mapped[arm.Hand] is not { } hand ) continue;
			// Separate arm skins need the authored elbow to keep their full reach through the aim blend.
			if ( _separateArms && _joints[i].Source >= 0 ) continue;
			var direction = (hand.Position - elbow.Position).Normal;
			var forward = hand.Rotation.Forward;
			var bend = (1 - direction.Dot( forward )).Clamp( 0, 1 );
			direction = Vector3.Lerp( direction, forward, bend * 0.65f ).Normal;
			_mapped[i] = elbow.WithPosition( hand.Position - direction * _joints[arm.Hand].BindLocal.Position.Length );
		}
		for ( var i = 0; i < _pose.Length; i++ )
		{
			ref readonly var joint = ref _joints[i];
			var pose = joint.Parent < 0 ? joint.BindLocal : _pose[joint.Parent].ToWorld( joint.BindLocal );
			if ( _mapped[i] is { } mapped )
			{
				if ( joint.FingerScale > 0 ) pose = mapped.WithScale( mapped.Scale * joint.FingerScale );
				else if ( joint.IsFinger && (!joint.HasContact || joint.Parent >= 0 && _joints[joint.Parent].HasContact && _joints[joint.Parent].IsFinger) )
					pose = pose.WithRotation( mapped.Rotation );
				else pose = mapped;
				var arm = joint.Arm;
				if ( arm.End >= 0 && _mapped[arm.End] is { } end && _mapped[arm.Hand] is { } hand )
				{
					// Aim the arm at its fitted joint while preserving the roll from its animation.
					var forward = (end.Position - pose.Position).Normal;
					pose = pose.WithRotation( joint.Source >= 0
						? Rotation.FromToRotation( pose.Rotation * _joints[arm.End].BindLocal.Position.Normal, forward ) * pose.Rotation
						: Rotation.LookAt( forward, hand.Rotation.Up ) );
				}
			}
			// Source has no separate metacarpals. Aim our palm bones and any
			// unrecovered finger segment at its next known contact, instead of
			// leaving it in the replacement mesh's open-hand bind orientation.
			var knuckle = joint.AimChild;
			if ( !joint.HasContact && knuckle >= 0 && _mapped[knuckle] is { } contact && _joints[knuckle].HasContact )
			{
				var from = pose.Rotation * _joints[knuckle].BindLocal.Position;
				var to = contact.Position - pose.Position;
				if ( from.LengthSquared > 0.0001f && to.LengthSquared > 0.0001f )
					pose = pose.WithRotation( Rotation.FromToRotation( from.Normal, to.Normal ) * pose.Rotation );
			}
			var twist = joint.Twist;
			if ( twist.Lower >= 0 )
				pose = new Transform( Vector3.Lerp( _pose[twist.Lower].Position, _pose[twist.Hand].Position, twist.Weight ),
					Rotation.Slerp( _pose[twist.Lower].Rotation, _pose[twist.Hand].Rotation, twist.Weight ) );
			// Match the hands actually present in the mounted viewmodel. An absent
			// arm has no authored grip or animation and must not be synthesized.
			if ( !joint.Supported ) pose = new Transform( Vector3.Zero, Rotation.Identity, Vector3.Zero );
			_pose[i] = pose;
		}
	}
}
