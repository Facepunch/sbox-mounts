using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class CorpseDamage : Component, Component.IDamageable
{
	public enum BodyHalf { Whole, Upper, Lower }
	[Property] public BodyHalf Half { get; set; }
	[Property] public MountedPawn.WaistCut Waist { get; set; }
	[Property] public PawnLimbs Limbs { get; set; }
	[Property] public int Missing { get; set; }
	[Property] public GameObject Neck { get; set; }

	public record struct HeadSettings( float Radius, float Mass, float LaunchSpeed, string CutSound );
	[Property] public MountedPawn.HeadBurstSettings Burst { get; set; }
	[Property] public ModelRenderer Head { get; set; }
	[Property] public string BloodEffect { get; set; }
	[Property] public string NeckSpout { get; set; }
	[Property] public HeadSettings HeadPhysics { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateHead ) )] bool HeadSevered { get; set; }

	void UpdateHead( bool before, bool severed )
	{
		if ( Head.IsValid() ) Head.GameObject.Enabled = !severed;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || hit.Damage <= 0 ) return;
		if ( BloodEffect is not null && PawnBlood.MakesBlood( hit ) )
			PawnBlood.Impact( BloodEffect, GameObject, WorldPosition, hit.Position, Vector3.Zero, hit.Impulse ?? hit.Position - hit.Origin, false );
		bool blast = MountedPawn.ExplosionDismemberment && hit.Tags.Has( "explosion" );
		bool rifle = hit.Tags.Has( "super_rifle" );
		bool headshot = !HeadSevered && Head.IsValid() && SeveredHeadBlood.CanBurst( hit )
			&& Head.WorldPosition.DistanceSquared( hit.Position ) <= HeadPhysics.Radius * HeadPhysics.Radius;
		if ( !headshot && !blast && !rifle && !hit.Tags.HasAny( "machete", "sledge", "scythe" ) ) return;
		var physics = GetComponent<ModelPhysics>();
		if ( !physics.IsValid() ) return;
		if ( blast )
		{
			var cut = MountedPawn.BlastRegion();
			if ( cut < 4 ) CutLimb( physics, cut, false );
			else if ( cut == 4 ) Split( physics, Waist with { Sound = null } );
			return;
		}
		var position = hit.Position;
		// A traced contact belongs to the current physics step. Compare it in the same pose as the rendered bones.
		if ( hit.Shape?.Body is { } struck )
		{
			foreach ( var body in physics.Bodies )
			{
				if ( body.Component.PhysicsBody != struck ) continue;
				if ( physics.Renderer.TryGetBoneTransform( physics.Model.Bones.AllBones[body.Bone], out var pose ) )
					position = pose.PointToWorld( struck.Transform.PointToLocal( position ) );
				break;
			}
		}
		if ( headshot || hit.Tags.Has( "sledge" ) )
		{
			if ( !HeadSevered && Head.IsValid() && (headshot || position.z > WorldPosition.z) )
			{
				HeadSevered = true;
				MountedPawn.BurstHead( Burst, hit.Position );
				StartNeckSpout();
			}
			return;
		}
		var distance = !HeadSevered && Head.IsValid() && Neck.IsValid() ? Neck.WorldPosition.DistanceSquared( position ) : float.MaxValue;
		var special = hit.Tags.Has( "scythe" ) ? MountedPawn.PosedScytheRegion( physics.Renderer, position, !HeadSevered && Head.IsValid() ? Neck : null,
			Limbs, Half == BodyHalf.Whole, Half != BodyHalf.Upper, false ) : null;
		if ( special == MountedPawn.Torso && Split( physics, Waist ) ) return;
		if ( special == MountedPawn.BothLegs )
		{
			CutLimb( physics, 2 );
			CutLimb( physics, 3 );
			return;
		}
		var region = special == -1 ? -1 : Limbs.Closest( physics.Renderer, position, Missing, distance );
		if ( region < 0 )
		{
			if ( rifle || HeadSevered || !Head.IsValid() ) return;
			MountedPawn.DetachHead( Head, HeadPhysics.Radius, HeadPhysics.Mass, HeadPhysics.LaunchSpeed, Burst, BloodEffect, hit );
			StartNeckSpout();
			HeadSevered = true;
			if ( HeadPhysics.CutSound is not null ) MountedPawn.PlaySoundAt( HeadPhysics.CutSound, hit.Position );
			return;
		}
		CutLimb( physics, region, !rifle );
	}

	void StartNeckSpout()
	{
		if ( BloodEffect is not null && NeckSpout is not null && Neck.IsValid() && Neck.GetComponentInChildren<BloodSpout>() is null )
			BloodSpout.Attach( Neck, NeckSpout, BloodEffect );
	}

	bool Split( ModelPhysics physics, MountedPawn.WaistCut cut )
	{
		if ( Half != BodyHalf.Whole || !cut.GetModels( physics.Model, out var upper, out var lower ) ) return false;
		MakeHalf( physics, upper, true, cut );
		MakeHalf( physics, lower, false, cut );
		GameObject.Destroy();
		return true;
	}

	void MakeHalf( ModelPhysics source, Model model, bool upper, MountedPawn.WaistCut cut )
	{
		var body = new GameObject( false, GameObject.Name ) { WorldTransform = WorldTransform, NetworkMode = NetworkMode.Object };
		body.Tags.Add( "corpse", "ragdoll", "removable" );
		var renderer = body.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.CreateBoneObjects = true;
		for ( int i = 0; i < model.Materials.Length; i++ )
			if ( source.Renderer.Materials.GetOverride( i ) is { } skin ) renderer.Materials.SetOverride( i, skin );

		var cuts = body.AddComponent<CorpseDamage>();
		cuts.Half = upper ? BodyHalf.Upper : BodyHalf.Lower;
		cuts.Missing = Missing | (upper ? 12 : 3);
		cuts.Limbs = Limbs;
		cuts.BloodEffect = BloodEffect;
		var physics = body.AddComponent<ModelPhysics>();
		physics.Model = model;
		physics.Renderer = renderer;
		using ( Scene.BatchGroup() ) body.Enabled = true;
		var bones = source.Model.Bones;
		var seam = bones.GetBone( "MALE01 spine1" );
		foreach ( var visual in source.Renderer.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( visual == source.Renderer || visual.GameObject.Parent is not { } parent ) continue;
			var bone = bones.GetBone( parent.Name );
			if ( bone is null || parent != source.Renderer.GetBoneObject( bone.Name ) ) continue;
			var ancestor = bone;
			while ( ancestor is not null && ancestor != seam ) ancestor = ancestor.Parent;
			if ( (ancestor == seam) != upper ) continue;
			var copy = visual.GameObject.Clone( visual.LocalTransform.WithScale( 1 ), renderer.GetBoneObject( bone.Name ), startEnabled: visual.GameObject.Enabled );
			if ( visual != Head || HeadSevered ) continue;
			cuts.Head = copy.GetComponent<ModelRenderer>( true );
			cuts.Neck = renderer.GetBoneObject( "MALE01 neck" );
			cuts.HeadPhysics = HeadPhysics;
			cuts.NeckSpout = NeckSpout;
			cuts.Burst = Burst;
		}
		if ( GetComponent<DeadBodyMarker>() is { } marker )
		{
			var notice = body.AddComponent<DeadBodyMarker>();
			notice.Range = marker.Range;
			notice.Interval = marker.Interval;
		}
		// Both half models keep the original skeleton. Transfer the current simulation, including prior cuts.
		foreach ( var part in physics.Bodies )
		{
			var original = source.Renderer.GetBoneObject( bones.AllBones[part.Bone] )?.GetComponent<Rigidbody>();
			if ( !original.IsValid() ) continue;
			part.Component.WorldTransform = original.WorldTransform;
			part.Component.Velocity = original.Velocity;
			part.Component.AngularVelocity = original.AngularVelocity;
		}
		if ( GetComponent<CorpseImpact>() is { } impact ) CorpseImpact.Attach( physics, impact.Effect, impact.Interval );
		cut.Finish( renderer, physics, upper );
		body.NetworkSpawn( true, null );
		cut.Bleed( body, upper );
	}

	void CutLimb( ModelPhysics physics, int region, bool playSound = true )
	{
		if ( (Missing & (1 << region)) != 0 || !Limbs.Detach( physics.Renderer, region, playSound ) ) return;
		Missing |= 1 << region;
		Limbs.PoseRagdoll( physics.Renderer, physics, 1 << region );
	}
}
