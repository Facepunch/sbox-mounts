namespace IdTech3.jedi;

/// <summary>Shared original legs/torso pose composition for imported NPCs and players.</summary>
public sealed class JediCharacterPose : IDisposable
{
	private SceneWorld samplingWorld;
	private SceneModel torso, lowerBody;
	private Model cachedModel;
	private BoneCollection.Bone[] upper;
	private readonly Dictionary<int, Transform> combined = new();
	private readonly Dictionary<int, Transform> displayedLocal = new(), blendFrom = new();
	private string previousLegs, previousTorso;
	private TimeSince blendAge, torsoBlendAge;
	private bool previousMirror;
	private Rotation displayedTorsoRoot, fromTorsoRoot;
	private bool hasDisplayedTorsoRoot;
	private void BlendPose( SkinnedModelRenderer renderer, string legs, string weaponPose, float seconds, bool mirror )
	{
		var bones = cachedModel.Bones.AllBones.OrderBy( b => b.Index ).ToArray();
		// Include legs and root, not just the upper-body override subtree.
		foreach ( var bone in bones )
			if ( !combined.ContainsKey( bone.Index ) )
				combined[bone.Index] = renderer.WorldTransform.ToLocal( renderer.SceneModel.GetBoneWorldTransform( bone.Index ) );
		bool legsChanged = previousLegs != legs || previousMirror != mirror;
		bool torsoChanged = previousTorso != weaponPose;
		bool IsUpper( int index ) => upper.Any( b => b.Index == index );
		if ( legsChanged || torsoChanged )
		{
			foreach ( var item in displayedLocal )
				if ( IsUpper( item.Key ) ? torsoChanged : legsChanged )
					blendFrom[item.Key] = item.Value;
			if ( legsChanged )
				blendAge = 0;
			if ( torsoChanged )
			{
				torsoBlendAge = 0;
				if ( hasDisplayedTorsoRoot )
					fromTorsoRoot = displayedTorsoRoot;
			}
			previousLegs = legs;
			previousTorso = weaponPose;
			previousMirror = mirror;
		}
		var targets = new Dictionary<int, Transform>( combined );
		foreach ( var bone in bones )
		{
			var local = bone.Parent == null ? targets[bone.Index] : targets[bone.Parent.Index].ToLocal( targets[bone.Index] );
			float amount = seconds > 0 ? Math.Clamp( (IsUpper( bone.Index ) ? torsoBlendAge : blendAge) / seconds, 0, 1 ) : 1;
			amount = amount * amount * (3 - 2 * amount);
			if ( blendFrom.TryGetValue( bone.Index, out var from ) )
			{
				local.Position = Vector3.Lerp( from.Position, local.Position, amount );
				local.Rotation = Rotation.Slerp( from.Rotation, local.Rotation, amount );
				local.Scale = Vector3.Lerp( from.Scale, local.Scale, amount );
			}
			var pose = bone.Parent == null ? local : combined[bone.Parent.Index].ToWorld( local );
			if ( bone.IsNamed( "lower_lumbar" ) )
			{
				// The torso aims in model space. Reattaching its target local rotation to
				// an in-between pelvis would add the pelvis transition a second time.
				if ( !hasDisplayedTorsoRoot )
					fromTorsoRoot = targets[bone.Index].Rotation;
				pose.Rotation = Rotation.Slerp( fromTorsoRoot, targets[bone.Index].Rotation, amount );
				displayedTorsoRoot = pose.Rotation;
				hasDisplayedTorsoRoot = true;
				local = bone.Parent == null ? pose : combined[bone.Parent.Index].ToLocal( pose );
			}
			displayedLocal[bone.Index] = local;
			combined[bone.Index] = pose;
			renderer.SceneModel.SetBoneOverride( bone.Index, pose );
			var go = renderer.GetBoneObject( bone.Index );
			if ( go.IsValid() )
			{
				go.Flags |= GameObjectFlags.ProceduralBone | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				go.WorldTransform = renderer.WorldTransform.ToWorld( pose );
			}
		}
	}
	public bool Apply( SkinnedModelRenderer renderer, string legs, float playback, string weaponPose, float poseTime, float aimPitch, float aimYaw = 0, float blendSeconds = 0, bool mirrorLegs = false, bool followLegsTime = false, bool authoredFullBody = false )
	{
		if ( !renderer.IsValid() || renderer.Model is not { IsError: false } model || renderer.SceneModel is not { } sceneModel || !sceneModel.IsValid() )
			return false;
		if ( torso == null || cachedModel != model )
		{
			Dispose();
			cachedModel = model;
			samplingWorld = new SceneWorld();
			torso = new SceneModel( samplingWorld, model, global::Transform.Zero ) { UseAnimGraph = false };
			lowerBody = new SceneModel( samplingWorld, model, global::Transform.Zero ) { UseAnimGraph = false };
			bool IsUpper( BoneCollection.Bone bone ) => bone != null && (bone.IsNamed( "lower_lumbar" ) || IsUpper( bone.Parent ));
			upper = model.Bones.AllBones.Where( IsUpper ).OrderBy( b => b.Index ).ToArray();
		}
		if ( !torso.CurrentSequence.SequenceNames.Contains( legs ) || !torso.CurrentSequence.SequenceNames.Contains( weaponPose ) )
			return false;
		if ( renderer.Sequence.Name != legs )
		{
			var previous = renderer.Sequence.Name ?? "";
			bool stride = previous.Contains( "walk" ) || previous.Contains( "run" ) || previous.Contains( "strafe" );
			float phase = renderer.Sequence.TimeNormalized;
			renderer.Sequence.Name = legs;
			renderer.Sequence.Time = blendSeconds > 0 && stride && (legs.Contains( "walk" ) || legs.Contains( "run" ) || legs.Contains( "strafe" )) ? phase * renderer.Sequence.Duration : 0;
		}
		if ( blendSeconds > 0 )
			renderer.Sequence.Blending = false;
		renderer.Sequence.Looping = !authoredFullBody && !legs.Contains( "jump" ) && !legs.Contains( "land" ) && !legs.StartsWith( "both_a" ) && !legs.StartsWith( "both_s1_" ) && !legs.StartsWith( "both_s2_" ) && !legs.StartsWith( "both_s3_" ) && !legs.StartsWith( "both_r1_" ) && !legs.StartsWith( "both_r2_" ) && !legs.StartsWith( "both_r3_" );
		renderer.Sequence.PlaybackRate = playback;
		sceneModel.ClearBoneOverrides();
		// The live renderer can still expose its bind pose after a model swap.
		lowerBody.CurrentSequence.Name = legs;
		lowerBody.CurrentSequence.Time = authoredFullBody ? poseTime : renderer.Sequence.Time;
		lowerBody.Update( 0 );
		foreach ( var bone in model.Bones.AllBones )
			sceneModel.SetBoneOverride( bone.Index, lowerBody.GetBoneWorldTransform( bone.Index ) );
		sceneModel.Update( 0 );
		if ( authoredFullBody )
		{
			combined.Clear();
			BlendPose( renderer, legs, weaponPose, blendSeconds, false );
			return true;
		}
		if ( mirrorLegs )
		{
			// The two original run-strafe clips are identical. Reflect only leg motion,
			// relative to anatomical bind frames. Root/pelvis/Motion must never flip.
			bool IsLeg( BoneCollection.Bone b ) => b != null && (b.IsNamed( "lfemurYZ" ) || b.IsNamed( "rfemurYZ" ) || IsLeg( b.Parent ));
			var lower = model.Bones.AllBones.Where( IsLeg ).ToArray();
			var raw = lower.ToDictionary( b => b.Index, b => renderer.WorldTransform.ToLocal( sceneModel.GetBoneWorldTransform( b.Index ) ) );
			Vector3 Reflect( Vector3 v ) => new( v.x, -v.y, v.z );
			Rotation ReflectRotation( Rotation r ) => Rotation.LookAt( Reflect( r.Forward ), Reflect( r.Up ) );
			foreach ( var bone in lower )
			{
				string name = bone.Name;
				var other = model.Bones.GetBone( (name.StartsWith( "l" ) ? "r" : "l") + name.Substring( 1 ) );
				if ( other == null || !raw.TryGetValue( other.Index, out var source ) )
					continue;
				var sourceBind = model.GetBoneTransform( other.Index );
				var targetBind = model.GetBoneTransform( bone.Index );
				var deltaRotation = source.Rotation * sourceBind.Rotation.Inverse;
				var deltaPosition = source.Position - deltaRotation * sourceBind.Position;
				var reflectedDelta = ReflectRotation( deltaRotation );
				var reflected = targetBind;
				reflected.Rotation = reflectedDelta * targetBind.Rotation;
				reflected.Position = reflectedDelta * targetBind.Position + Reflect( deltaPosition );
				sceneModel.SetBoneOverride( bone.Index, reflected );
			}
			sceneModel.Update( 0 );
		}
		torso.CurrentSequence.Name = weaponPose;
		torso.CurrentSequence.Time = followLegsTime ? renderer.Sequence.Time : poseTime;
		torso.Update( 0 );
		combined.Clear();
		Transform BasePose( int index ) => renderer.WorldTransform.ToLocal( sceneModel.GetBoneWorldTransform( index ) );
		// The torso's Motion bone carries the authored facing offset relative to the current legs.
		// BG_G2ClientSpineAngles subtracts this before spreading view angles up the spine.
		var correction = new Angles( aimPitch, aimYaw, 0 );
		if ( model.Bones.GetBone( "Motion" ) is { } motion )
		{
			var motionPose = (motion.Parent == null ? global::Transform.Zero : BasePose( motion.Parent.Index )).ToWorld( torso.GetParentSpaceBone( motion.Index ) );
			var motionAngles = Rotation.LookAt( -motionPose.Rotation.Left ).Angles();
			float roll = -Rotation.LookAt( -motionPose.Rotation.Forward ).Angles().pitch;
			// Ghoul2 applies roll through its mapped bone axes; s&box model-space roll
			// has the opposite sign. Subtracting it here doubled the lateral lean.
			correction = new Angles( aimPitch - motionAngles.pitch, aimYaw - motionAngles.yaw, roll );
		}
		var neckCorrection = Rotation.Identity;
		foreach ( var bone in upper )
		{
			var parent = bone.Parent;
			var parentPose = parent == null ? global::Transform.Zero : combined.GetValueOrDefault( parent.Index, renderer.WorldTransform.ToLocal( sceneModel.GetBoneWorldTransform( parent.Index ) ) );
			var local = torso.GetParentSpaceBone( bone.Index );
			var pose = parentPose.ToWorld( local );
			var weight = bone.IsNamed( "lower_lumbar" ) ? new Vector3( .4f, .45f, .45f ) : bone.IsNamed( "upper_lumbar" ) ? new Vector3( .4f, .35f, .35f ) : bone.IsNamed( "thoracic" ) ? new Vector3( .2f, .2f, .2f ) : Vector3.Zero;
			pose.Rotation = Rotation.From( correction.pitch * weight.x, correction.yaw * weight.y, correction.roll * weight.z ) * pose.Rotation;
			// Authored ready poses include a downward/sideways head glance. Face the same
			// view direction as the combat brain, splitting the correction over neck and head.
			if ( bone.IsNamed( "cervical" ) && model.Bones.GetBone( "cranium" ) is { } head )
			{
				var predicted = pose.ToWorld( torso.GetParentSpaceBone( head.Index ) );
				var faceAxis = model.GetBoneTransform( head.Index ).Rotation.Inverse * Vector3.Forward;
				var facing = Rotation.LookAt( predicted.Rotation * faceAxis ).Angles();
				float pitchError = Math.Clamp( (aimPitch - facing.pitch + 540) % 360 - 180, -50, 50 );
				float yawError = Math.Clamp( (aimYaw - facing.yaw + 540) % 360 - 180, -70, 70 );
				neckCorrection = Rotation.From( facing.pitch + pitchError, facing.yaw + yawError, 0 ) * Rotation.From( facing.pitch, facing.yaw, 0 ).Inverse;
				pose.Rotation = Rotation.Slerp( Rotation.Identity, neckCorrection, 1f / 3 ) * pose.Rotation;
			}
			if ( bone.IsNamed( "cranium" ) )
				pose.Rotation = Rotation.Slerp( Rotation.Identity, neckCorrection, 2f / 3 ) * pose.Rotation;
			combined[bone.Index] = pose;
			sceneModel.SetBoneOverride( bone.Index, pose );
			var boneObject = renderer.GetBoneObject( bone.Index );
			if ( boneObject.IsValid() )
			{
				boneObject.Flags |= GameObjectFlags.ProceduralBone | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				boneObject.WorldTransform = renderer.WorldTransform.ToWorld( pose );
			}
		}
		if ( blendSeconds > 0 )
			BlendPose( renderer, legs, weaponPose, blendSeconds, mirrorLegs );
		sceneModel.Update( 0 );
		return true;
	}
	public Transform BonePose( SkinnedModelRenderer renderer, int index ) => combined.TryGetValue( index, out var pose ) ? pose : renderer.WorldTransform.ToLocal( renderer.SceneModel.GetBoneWorldTransform( index ) );
	public void Dispose()
	{
		samplingWorld?.Delete();
		samplingWorld = null;
		torso = null;
		lowerBody = null;
		cachedModel = null;
		upper = null;
		combined.Clear();
		displayedLocal.Clear();
		blendFrom.Clear();
		previousLegs = null;
		previousTorso = null;
		hasDisplayedTorsoRoot = false;
	}
}
