using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public record struct PawnLimbs( string[] Bones, string[] LimbModels, string[] StumpModels, PawnLimbs.Physics DetachedLimb, string LimbCutSound )
{
	public string[] Halves { get; set; }
	public SeveredPartBlood.Settings Damage { get; set; }
	public string BloodEffect { get; set; }
	public StumpBlood.Effect StumpBlood { get; set; }

	public record struct Physics( float Mass, float Radius, float Height, float Momentum, float Spin );

	internal int Closest( SkinnedModelRenderer renderer, Vector3 position, int missing, float distance )
	{
		int region = -1;
		for ( int i = 0; Bones is not null && i + 1 < Bones.Length; i += 2 )
		{
			if ( (missing & (1 << (i / 2))) != 0 && Game.Random.Float() >= 0.2f ) continue;
			var bone = renderer.Model.Bones.GetBone( Bones[i] );
			if ( bone is null || !renderer.TryGetBoneTransform( bone, out var pose ) ) continue;
			var candidate = position.DistanceSquared( pose.Position );
			if ( candidate >= distance ) continue;
			distance = candidate;
			region = i / 2;
		}
		return region;
	}

	internal bool Detach( SkinnedModelRenderer renderer, int region, bool playSound )
	{
		if ( Bones is null || region * 2 + 1 >= Bones.Length ) return false;
		var bone = renderer.Model.Bones.GetBone( Bones[region * 2 + 1] );
		if ( bone is null || !renderer.TryGetBoneTransform( bone, out var pose ) ) return false;
		if ( LimbModels?[region] is { } limbPath && Model.Load( limbPath ) is { IsError: false } model )
		{
			var forward = pose.Rotation.Forward;
			var position = pose.Position + forward * (25 * Units.InchesPerUnit);
			var part = new GameObject( false, "Severed limb" ) { WorldPosition = position, WorldRotation = Rotation.LookAt( forward ), NetworkMode = NetworkMode.Object };
			part.Tags.Add( "debris" );
			if ( BloodEffect is not null )
			{
				var blood = part.AddComponent<SeveredPartBlood>();
				blood.Effect = BloodEffect;
				blood.Damage = Damage;
				blood.First = Halves?[region * 2];
				blood.Second = Halves?[region * 2 + 1];
			}
			MountedPawn.AddPartModel( renderer, part, model );
			var collider = part.AddComponent<HullCollider>();
			collider.Type = HullCollider.PrimitiveType.Cylinder;
			collider.Radius = DetachedLimb.Radius;
			collider.Height = DetachedLimb.Height;
			var body = part.AddComponent<Rigidbody>();
			if ( DetachedLimb.Mass > 0 ) body.MassOverride = DetachedLimb.Mass;
			part.Enabled = true;
			if ( DetachedLimb.Mass > 0 ) body.Velocity = ((position - renderer.WorldPosition).Normal + Vector3.Random.Normal * 0.01f) * (DetachedLimb.Momentum / DetachedLimb.Mass);
			body.AngularVelocity = Vector3.Random * DetachedLimb.Spin;
			part.NetworkSpawn( true, null );
			if ( BloodEffect is not null && GameObject.GetPrefab( BloodEffect )?.GetComponent<PawnBlood>() is { } bloodFx )
			{
				PawnBlood.AttachedBurst( part, null, bloodFx.LimbDrips );
				MountedPawn.PlayBurst( bloodFx.LimbBurst, pose.Position );
			}
		}
		if ( StumpModels?[region] is { } stumpPath && Model.Load( stumpPath ) is { IsError: false } stump && renderer.GetBoneObject( Bones[region * 2] ) is { } joint )
		{
			// The separate stump mesh keeps its size when the underlying limb bone shrinks.
			var end = new GameObject( joint, true, "Stump" ) { LocalTransform = global::Transform.Zero.WithScale( 1 / MountedPawn.CutRootScale ), NetworkMode = NetworkMode.Object };
			MountedPawn.AddPartModel( renderer, end, stump );
			end.NetworkSpawn( true, null );
			StumpBlood.Play( end, null );
		}
		if ( playSound && LimbCutSound is not null ) MountedPawn.PlaySoundAt( LimbCutSound, pose.Position );
		return true;
	}

	internal void PoseRagdoll( SkinnedModelRenderer renderer, ModelPhysics physics, int missing )
	{
		var bones = renderer.Model.Bones;
		for ( int region = 0; region < 4; region++ )
		{
			if ( (missing & (1 << region)) == 0 ) continue;
			var root = bones.GetBone( Bones[region * 2] );
			var end = bones.GetBone( Bones[region * 2 + 1] );
			if ( !renderer.TryGetBoneTransform( root, out var joint ) || !renderer.TryGetBoneTransform( end, out var tip ) || tip.Scale == Vector3.Zero ) continue;

			foreach ( var body in physics.Bodies )
			{
				var bone = bones.AllBones[body.Bone];
				while ( bone is not null && bone != end && bone != root ) bone = bone.Parent;
				if ( bone is null ) continue;
				var transform = body.Component.WorldTransform;
				var offset = (bone == end ? tip.Position : transform.Position) - joint.Position;
				body.Component.WorldTransform = transform.WithPosition( joint.Position + offset * MountedPawn.CutRootScale )
					.WithScale( bone == end ? Vector3.Zero : transform.Scale * MountedPawn.CutRootScale );
			}
		}
	}
}
