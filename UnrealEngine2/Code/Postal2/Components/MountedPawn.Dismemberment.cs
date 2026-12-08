using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	internal const float CutRootScale = 0.2f;

	[Property, Alias( "SurvivesMacheteHits" )] public bool SurvivesDismemberment { get; set; }
	[Property, Alias( "ZombieFace" )] public ModelRenderer SeverableHead { get; set; }
	[Property, Alias( "ZombieNeck" )] public GameObject Neck { get; set; }
	[Property] public PawnLimbs Limbs { get; set; }
	[Property] public float HeadRadius { get; set; }
	[Property] public ZombieHead.DissolveSettings HeadDissolve { get; set; }
	[Property] public float HeadNoticeRadius { get; set; }
	[Property] public float HeadNoticeInterval { get; set; }
	[Property] public string NeckCutSound { get; set; }
	public record struct HeadBurstSettings( string Effect, string Sound );
	[Property] public HeadBurstSettings HeadBurst { get; set; }
	[Property] public float SledgeScale { get; set; } = 1;
	[Property] public float ZombieSmashScale { get; set; } = 1;
	[Property] public float ScytheScale { get; set; } = 1;
	[Property] public float MacheteScale { get; set; } = 1;
	[Property] public float HeadMass { get; set; }
	[Property] public float HeadLaunchSpeed { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateSeverableHead ) )] bool HeadSevered { get; set; }

	void UpdateSeverableHead( bool before, bool severed )
	{
		if ( SeverableHead.IsValid() ) SeverableHead.GameObject.Enabled = !severed;
	}

	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateLimbPose ) )] int MissingLimbs { get; set; }

	void UpdateLimbPose( int before, int after )
	{
		for ( int i = 0; i < 4; i++ )
			if ( ((before ^ after) & (1 << i)) != 0 )
				Renderer?.Animation.Parameters.TrySet( $"sever_{i}", (after & (1 << i)) != 0 );
	}

	// Limb pairs are ordered left arm, right arm, left leg, right leg. -1 denotes the head.
	int HitRegion( DamageInfo hit )
	{
		var position = hit.Position;
		if ( CrawlPose == (int)CrawlStage.Upright && !Crouching )
		{
			if ( Neck.IsValid() && position.z > Neck.WorldPosition.z - 10 * Units.InchesPerUnit ) return -1;
			bool left = (position - WorldPosition).Dot( WorldRotation.Left ) > 0;
			if ( position.z > WorldPosition.z + ContactHeight * 0.5f - 25 * Units.InchesPerUnit ) return left ? 0 : 1;
			return (left && (MissingLimbs & 4) == 0) || (MissingLimbs & 8) != 0 ? 2 : 3;
		}

		var distance = !HeadSevered && SeverableHead.IsValid() && Neck.IsValid() ? position.DistanceSquared( Neck.WorldPosition ) : float.MaxValue;
		if ( (MissingLimbs & 12) != 0 && hit.Tags.Has( "flying_machete" ) ) distance *= 0.25f;
		return Limbs.Closest( Renderer, position, MissingLimbs, distance );
	}

	public record struct WaistCut( string TorsoStump, string PelvisStump, Vector3 Offset, string Sound, float Momentum )
	{
		public StumpBlood.Effect StumpBlood { get; set; }
		public TorsoGuts.Settings Guts { get; set; }
		public string Curl { get; set; }
		public string Snake { get; set; }

		internal void Bleed( GameObject body, bool upper )
		{
			if ( upper )
			{
				PawnBlood.AttachedBurst( body, "MALE01 spine1", Curl );
				PawnBlood.AttachedBurst( body, "MALE01 spine1", Snake );
			}
			else StumpBlood.Play( body, "MALE01 spine" );
		}

		internal bool GetModels( Model source, out Model upper, out Model lower )
		{
			upper = Model.Load( $"{source.ResourcePath}/upper.vmdl" );
			lower = Model.Load( $"{source.ResourcePath}/lower.vmdl" );
			return upper is { IsError: false } && lower is { IsError: false };
		}

		internal void Finish( SkinnedModelRenderer renderer, ModelPhysics physics, bool upper )
		{
			var stump = upper ? TorsoStump : PelvisStump;
			var joint = renderer.GetBoneObject( upper ? "MALE01 spine2" : "MALE01 spine" );
			if ( joint.IsValid() && stump is not null && Model.Load( stump ) is { IsError: false } cap )
			{
				var end = new GameObject( joint, true, "Waist stump" ) { LocalPosition = upper ? -Offset : Offset };
				AddPartModel( renderer, end, cap );
				if ( renderer.GameObject.Network.Active ) end.NetworkSpawn( true, null );
			}
			if ( !upper ) return;
			if ( Guts.Model is not null && renderer.GetBoneObject( "MALE01 spine1" ) is { } spine )
				TorsoGuts.Create( Guts, spine, renderer.GameObject.Network.Active );
			if ( Sound is not null ) PlaySoundAt( Sound, joint.IsValid() ? joint.WorldPosition : renderer.WorldPosition );
			if ( physics.IsValid() && Momentum > 0 && physics.Mass > 0 )
			{
				var velocity = (Vector3.Random.WithZ( 0 ).Normal + Vector3.Up) * (Momentum / physics.Mass);
				foreach ( var part in physics.Bodies ) part.Component.Velocity += velocity;
			}
		}
	}
	[Property] public WaistCut Waist { get; set; }
	DamageInfo waistCut;
	WaistCut? deathSplit;

	[ConVar( "postal2_explosion_dismemberment", Help = "Allow explosions to dismember POSTAL 2 bodies." )]
	public static bool ExplosionDismemberment { get; set; } = true;

	// Four equally likely limb cuts, a waist cut, or no cut. An already missing part is not rerolled.
	internal static int BlastRegion() => Game.Random.Int( 0, 5 );

	[Sync( SyncFlags.FromHost ), Change( nameof( OnUpperBodyChanged ) )] Model UpperBody { get; set; }
	bool MissingPelvis => UpperBody is not null;
	ZombieHead detachedHead;

	void OnUpperBodyChanged( Model previous, Model upper )
	{
		if ( upper is not null && Renderer.IsValid() && Renderer.Model != upper ) SetCorpseHalf( Renderer, upper, true );
	}

	void SplitLivingZombie( DamageInfo hit )
	{
		if ( !Waist.GetModels( Renderer.Model, out var upper, out var lower ) ) return;
		var split = hit.Tags.HasAny( "explosion", "double_shell" ) ? Waist with { Sound = null } : Waist;
		var simulate = !ForbidRagdoll && lower.Physics is { Parts.Count: > 0 };
		MakeCorpse( simulate, simulate || DeathGraph is null ? null : Sandbox.Animation.Graph.Load( DeathGraph ), lower, false );
		UpperBody = upper;
		split.Finish( Renderer, null, true );
		split.Bleed( Renderer.GameObject, true );
		MissingLimbs |= 12;
	}

	float ZombieSeverDamage()
	{
		if ( MissingLimbs != 15 || !HeadSevered || !detachedHead.IsValid() ) return 0;
		detachedHead.GameObject.Destroy();
		return Health;
	}

	void SetCorpseHalf( SkinnedModelRenderer renderer, Model half, bool upper )
	{
		var bones = Renderer.Model.Bones;
		var seam = bones.GetBone( "MALE01 spine1" );
		foreach ( var child in renderer.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( child == renderer ) continue;
			for ( var obj = child.GameObject.Parent; obj is not null && obj != renderer.GameObject; obj = obj.Parent )
			{
				var bone = bones.GetBone( obj.Name );
				if ( bone is null ) continue;
				while ( bone is not null && bone != seam ) bone = bone.Parent;
				if ( (bone == seam) != upper ) child.GameObject.Destroy();
				break;
			}
		}
		renderer.Model = half;
		for ( int i = 0; i < half.Materials.Length; i++ )
			if ( Renderer.Materials.GetOverride( i ) is { } skin ) renderer.Materials.SetOverride( i, skin );
	}

	internal const int BothLegs = 4, Torso = 5;

	int ScytheRegion( DamageInfo hit )
	{
		if ( !MissingPelvis && CrawlPose == (int)CrawlStage.Upright && !Crouching )
		{
			if ( Neck.IsValid() && hit.Position.z > Neck.WorldPosition.z - 15 * Units.InchesPerUnit ) return -1;
			return hit.Position.z < WorldPosition.z + ContactHeight * 0.5f - 15 * Units.InchesPerUnit ? BothLegs : Torso;
		}

		bool flying = (MissingLimbs & 12) != 0 && hit.Tags.Has( "flying_scythe" );
		return PosedScytheRegion( Renderer, hit.Position, !HeadSevered ? Neck : null, Limbs, !MissingPelvis, !MissingPelvis, flying ) ?? HitRegion( hit );
	}

	internal static int? PosedScytheRegion( SkinnedModelRenderer renderer, Vector3 position, GameObject neck, PawnLimbs limbs, bool whole, bool legs, bool biasHead )
	{
		float reach = 60 * Units.InchesPerUnit;
		if ( whole && renderer.TryGetBoneTransform( "MALE01 spine1", out var torso ) && position.Distance( torso.Position ) < reach ) return Torso;
		if ( neck.IsValid() && position.Distance( neck.WorldPosition ) < reach * (biasHead ? 2 : 1) ) return -1;
		if ( legs && limbs.Bones is { Length: >= 8 } && renderer.TryGetBoneTransform( limbs.Bones[4], out var leg ) && position.Distance( leg.Position ) < reach ) return BothLegs;
		return null;
	}

	void SeverLimb( int region, bool playSound = true )
	{
		if ( (MissingLimbs & (1 << region)) != 0 || !Limbs.Detach( Renderer, region, playSound ) ) return;
		MissingLimbs |= 1 << region;
		if ( region < 2 ) TossWeapon();
	}


	internal static void AddPartModel( SkinnedModelRenderer source, GameObject obj, Model model )
	{
		var visual = obj.AddComponent<ModelRenderer>();
		visual.Model = model;
		if ( model.Materials.Length > 0 && source.Materials.GetOverride( 0 ) is { } skin )
			visual.Materials.SetOverride( 0, skin );
	}

	bool TrySeverHead( DamageInfo hit )
	{
		if ( HeadSevered || !SeverableHead.IsValid() || !Neck.IsValid() ) return false;

		DetachHead( SeverableHead, HeadRadius, HeadMass, HeadLaunchSpeed, HeadBurst, BloodEffect, hit, Zombie ? this : null );
		HeadSevered = true;
		if ( Zombie ) Limbs.StumpBlood.Play( Renderer.GameObject, "MALE01 neck" );
		if ( NeckCutSound is not null ) PlaySoundAt( NeckCutSound, hit.Position );
		return true;
	}

	internal static void BurstHead( HeadBurstSettings settings, Vector3 position )
	{
		if ( settings.Sound is not null ) PlaySoundAt( settings.Sound, position );
		if ( settings.Effect is not null ) PlayBurst( settings.Effect, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlayBurst( string effect, Vector3 position )
	{
		if ( !Application.IsDedicatedServer ) GameObject.GetPrefab( effect )?.Clone( position );
	}

	internal static void DetachHead( ModelRenderer face, float radius, float mass, float speed, HeadBurstSettings burst, string bloodEffect, DamageInfo hit, MountedPawn zombie = null )
	{
		var head = new GameObject( false, zombie.IsValid() ? "Zombie head" : "Severed head" ) { NetworkMode = NetworkMode.Object, WorldTransform = face.WorldTransform };
		var visual = face.GameObject.Clone( global::Transform.Zero, head );
		head.AddComponent<SphereCollider>().Radius = radius / head.WorldScale.x;
		var body = head.AddComponent<Rigidbody>();
		body.MassOverride = mass;
		if ( zombie.IsValid() )
		{
			var detached = head.AddComponent<ZombieHead>();
			detached.Zombie = zombie;
			zombie.detachedHead = detached;
			detached.Notice = (zombie.HeadNoticeRadius, zombie.HeadNoticeInterval);
			detached.Visual = visual;
			detached.Dissolve = zombie.HeadDissolve;
		}
		if ( !zombie.IsValid() && bloodEffect is not null )
		{
			var detached = head.AddComponent<SeveredHeadBlood>();
			detached.Effect = bloodEffect;
			detached.Burst = burst;
		}
		head.Enabled = true;
		body.Velocity = (Vector3.Up + Vector3.Random.Normal * 0.05f) * speed;
		head.NetworkSpawn( true, null );
		if ( bloodEffect is not null )
			PawnBlood.PoppedHead( bloodEffect, head, hit.Position, hit.Impulse ?? Vector3.Zero, Sandbox.Npcs.BaseNpc.GetVelocity( face.GameObject.Root ) );
	}
}
