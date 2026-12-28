using System;
using Sandbox.Animation;

namespace Source1;

/// <summary>A ground rule connects an animated ankle to a contact patch on the supporting surface.</summary>
internal sealed class GroundFoot( Model model, string bone, BoneCollection.Bone offset )
{
	static readonly string[] IgnoredTags = ["npc", "player", "playercontroller", "trigger"];
	internal static readonly string[] Channels = ["weight", "height", "radius", "floor", "latch", "release"];
	internal static string Set( string bone ) => $"ground:{bone}";
	internal static string Channel( string bone, string channel ) => $"ground:{bone}:{channel}";
	internal static string Offset( string bone ) => $"ground_offset:{bone}";
	internal const string PoseMask = "ground_pose";

	internal static IEnumerable<GroundFoot> Create( Model model, SourceModelAnimationData data )
	{
		foreach ( var bone in data.GroundBones )
		{
			var end = model.Bones.GetBone( bone );
			if ( end?.Parent?.Parent is null || model.Bones.GetBone( Offset( bone ) ) is not { } offset ) continue;
			yield return new GroundFoot( model, bone, offset );
		}
	}

	readonly string _set = Set( bone );
	readonly string[] _channels = Channels.Select( c => Channel( bone, c ) ).ToArray();
	internal string UnlatchChannel { get; } = SourceAnimations.UnlatchChannel( bone );
	internal string ReleaseChannel { get; } = SourceAnimations.ReleaseChannel( bone );
	internal float Latch( Sandbox.Animation.Clip clip, float cycle ) =>
		clip.TryGetFloatChannel( cycle, _set, _channels[4], out var value ) ? value : 1;
	readonly BoneCollection.Bone _offset = offset;

	internal static string Animated( string bone ) => $"ik_animated:{bone}";
	readonly string _target = $"{Set( bone )}:target";
	readonly string _weight = $"{Set( bone )}:influence";
	readonly BoneCollection.Bone _animated = model.Bones.GetBone( Animated( bone ) );
	readonly BoneCollection.Bone _end = model.Bones.GetBone( bone );
	internal GameObject Owner { get; private set; }
	Transform? _contact;
	Vector3 _deltaPosition;
	Rotation _deltaRotation = Rotation.Identity;
	float _influence;
	ulong _lastFrame;
	TimeUntil _release;
	float _errorWeight;

	void ApplyLatch( Transform anchor, float latch, ref Vector3 center, ref Rotation heading )
	{
		if ( latch >= 1 )
		{
			if ( Owner.IsValid() ) anchor = Owner.WorldTransform.ToWorld( anchor );
			_deltaPosition = anchor.Position - center;
			_deltaRotation = heading.Inverse * anchor.Rotation;
		}
		else if ( latch < _influence )
		{
			// Fade the last correction as the limb returns to animation.
			float fraction = latch / _influence;
			_deltaPosition *= fraction;
			_deltaRotation = Rotation.Slerp( Rotation.Identity, _deltaRotation, fraction );
		}
		center += _deltaPosition;
		heading *= _deltaRotation;
	}

	void Release( SkinnedModelRenderer renderer )
	{
		_contact = null;
		_deltaPosition = default;
		_deltaRotation = Rotation.Identity;
		_influence = 0;
		Owner = null;
		renderer.Animation.Parameters.TrySet( _weight, 0f );
	}

	readonly record struct Contact( Transform Pad, Transform Offset, float Weight, Vector3 Hip, Vector3 AnimatedEnd, float Upper, float Lower )
	{
		public float MinReach => MathF.Abs( Upper - Lower );

		public Transform Target( Transform contact )
		{
			var target = contact.ToWorld( Offset );
			var reach = Vector3.Lerp( AnimatedEnd, target.Position - Hip, Weight );
			var limited = MdlFile.LimitReach( reach, AnimatedEnd, Upper, Lower );
			// The graph blends the effector by Weight, so only the weighted reach needs correcting.
			target.Position += (limited - reach) / Weight;
			return target;
		}
	}

	Contact? Estimate( SkinnedModelRenderer renderer, Transform offset, float weight, float latch )
	{
		// A missed contact clears the latch but the active rule continues its release.
		if ( Application.FrameCount - _lastFrame > 1 )
		{
			Release( renderer );
			_release = 0;
			_errorWeight = 0;
		}
		_lastFrame = Application.FrameCount;

		// The animated end is independent of the solved chain, so a previous correction cannot feed back.
		if ( _end?.Parent?.Parent is not { } rootBone || _animated?.Parent is not { } parent
			|| !renderer.TryGetBoneTransformLocal( _animated, out var local )
			|| !renderer.TryGetBoneTransformLocal( parent, out var root )
			|| !renderer.TryGetBoneTransform( parent, out var previousRoot )
			|| !renderer.TryGetBoneTransform( rootBone, out var joint ) ) return null;
		var currentRoot = renderer.WorldTransform.ToWorld( root );
		var animated = currentRoot.ToWorld( local );
		var pad = animated.ToWorld( offset.ToLocal( Transform.Zero ) );
		var upper = _end.Parent.LocalTransform.Position.Distance( rootBone.LocalTransform.Position ) * renderer.WorldScale.x;
		var lower = _end.LocalTransform.Position.Distance( _end.Parent.LocalTransform.Position ) * renderer.WorldScale.x;
		var hip = currentRoot.PointToWorld( previousRoot.PointToLocal( joint.Position ) );
		var minReach = MathF.Abs( upper - lower );

		// Fade the whole constraint before planting again.
		_errorWeight = Math.Clamp( _errorWeight + Time.Delta * (_release > 0 ? 4 : -4), 0, 1 );
		var release = _errorWeight * _errorWeight * (3 - 2 * _errorWeight);
		weight *= 1 - release;
		if ( release > 0 ) latch = _release > 0 ? MathF.Min( latch, 1 - release ) : 0;

		var center = pad.Position;
		var heading = pad.Rotation;
		_deltaPosition.z = 0;
		if ( _contact is { } anchor && latch > 0 )
		{
			ApplyLatch( anchor, latch, ref center, ref heading );
			var reach = (animated.Position + _deltaPosition).Distance( hip );
			if ( latch > .2f && (reach * .95f > upper + lower || reach < minReach
				|| MathF.Abs( _deltaRotation.w ) * 2 - 1 < .707f) )
				_release = .25f;
		}
		else
		{
			_contact = null;
			_deltaPosition = default;
			_deltaRotation = Rotation.Identity;
		}

		_influence = latch;
		return new Contact( new Transform( center, heading, pad.Scale ), offset, weight, hip, animated.Position - hip, upper, lower );
	}

	void Apply( SkinnedModelRenderer renderer, in Contact estimate, Transform contact, GameObject owner )
	{
		Owner = owner;
		if ( _influence >= 1 || _contact.HasValue )
		{
			var plant = _influence >= 1 ? contact : estimate.Pad;
			_contact = Owner.IsValid() ? Owner.WorldTransform.ToLocal( plant ) : plant;
		}
		var parameters = renderer.Animation.Parameters;
		if ( estimate.Weight > 0 ) parameters.TrySet( _target, estimate.Target( contact ) );
		parameters.TrySet( _weight, estimate.Weight );
	}

	internal readonly record struct Constraint( string Bone, GraphBuilder.Node Target, GraphBuilder.Node Weight, SourceModelAnimationData.Pole Pole )
	{
		internal GraphBuilder.Node Apply( GraphBuilder builder, GraphBuilder.Node input )
			=> builder.TwoBoneIK( input, Bone, Target, new()
			{
				Weight = Weight,
				BlendTime = 0,
				WorldSpace = true,
				SwivelMode = Pole is null ? GraphBuilder.IKSwivelMode.Parent : GraphBuilder.IKSwivelMode.PoleTarget,
				PoleTarget = Pole is null ? null : builder.TargetOffset( builder.BoneTarget( Pole.Joint ), Pole.Offset, Rotation.Identity )
			} );
	}

	internal Constraint Register( GraphBuilder builder, SourceModelAnimationData data )
		=> new( bone, builder.TargetParameter( _target ), builder.FloatParameter( _weight, 0, 1 ),
			data.Poles?.FirstOrDefault( p => p.End == bone ) );

	SceneTraceResult TraceGround( Vector3 hip, float minReach, Vector3 estimate, Sandbox.Npcs.BaseNpc npc, Vector3 center, Vector3 up, float height, float radius )
	{
		var bounds = new BBox( new( -radius, -radius, 0 ), new Vector3( radius, radius, radius * 2 ) );
		var span = up * height;
		var trace = npc.Scene.Trace.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( IgnoredTags );
		var hit = trace.Box( bounds, center + span, center - span ).Run();
		if ( hit.StartedSolid )
		{
			var closest = hip + (estimate - hip).Normal * (minReach * 1.01f);
			var thin = new BBox( bounds.Mins, bounds.Maxs.WithZ( 1 ) );
			hit = trace.Box( thin, center - (center - closest).Normal * height, center ).Run();
			if ( !hit.StartedSolid )
				hit = trace.Box( thin, hit.EndPosition, hit.EndPosition - span ).Run();
		}
		return hit;
	}

	public float? Update( SkinnedModelRenderer renderer, Sandbox.Npcs.BaseNpc npc, Transform origin, float unlatch, float influence )
	{
		float Read( int i ) => renderer.Animation.Debug.TryGetFloatChannel( _set, _channels[i], out var v ) ? v : 0;
		var weight = Read( 0 ) * influence;
		var height = Read( 1 ) * origin.Scale.z;
		var latch = MathF.Min( Read( 4 ), 1 - unlatch );
		if ( !npc.Animation.IsGrounded || weight < .001f || height <= 0
			|| !renderer.TryGetBoneTransformLocal( _offset, out var ankle )
			|| Estimate( renderer, ankle, weight, latch ) is not { } estimate )
		{
			Release( renderer );
			return null;
		}

		var up = origin.Rotation.Up;
		var radius = MathF.Max( 1, Read( 2 ) ) * origin.Scale.x;
		var pad = estimate.Pad;
		var center = pad.Position;
		var ground = center + up * (Read( 3 ) * origin.Scale.z - (center - origin.Position).Dot( up ));
		var hit = TraceGround( estimate.Hip, estimate.MinReach, center, npc, ground, up, height, radius );
		var world = hit.GameObject?.IsStatic == true || hit.Body?.BodyType == PhysicsBodyType.Static;
		if ( !hit.Hit || hit.StartedSolid && !world )
		{
			Release( renderer );
			return null;
		}

		var contact = hit.EndPosition;
		var rotation = origin.Rotation;
		if ( world && !hit.StartedSolid )
		{
			var normal = hit.Normal;
			const float limit = .832f;
			var dot = normal.Dot( up );
			if ( dot < limit )
				normal = (normal - up * dot).Normal * MathF.Sqrt( 1 - limit * limit ) + up * limit;
			if ( normal.z <= .9999f )
				contact.z -= normal.z > .707f ? radius * MathF.Sqrt( 1 - normal.z * normal.z ) / normal.z : radius;

			rotation = Rotation.LookAt( Vector3.Cross( pad.Rotation.Left, normal ), normal );
		}

		var surface = new Transform( contact, rotation, pad.Scale );
		// A plant persists across surface boundaries. Only moving platforms carry it.
		var owner = hit.Body?.BodyType == PhysicsBodyType.Keyframed ? hit.GameObject : null;
		Apply( renderer, estimate, surface, owner );

		// The authored release lifts a foot. A reach correction only fades the leg solve.
		return !hit.StartedSolid && Read( 5 ) < .1f ? contact.Dot( up ) : null;
	}
}
