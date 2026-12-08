using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public record struct CowHeadWound( string Model, string Stump, string Burst, string BurstSound, float Health, float Machete, float Scythe, float ShotgunRange, bool Undead )
{
	float BladeDamage( DamageInfo hit ) => hit.Damage * (hit.Tags.Has( "scythe" ) ? Scythe : hit.Tags.Has( "machete" ) ? Machete : 0);

	internal bool Breaks( DamageInfo hit, Vector3 forward, Vector3 center, float damage, out bool crush )
	{
		crush = hit.Tags.Has( "sledge" ) || (hit.Tags.Has( "buckshot" ) && hit.Attacker.IsValid() && hit.Attacker.WorldPosition.Distance( center ) < ShotgunRange );
		return forward.Dot( (hit.Position - center).Normal ) > -0.2f && (crush || damage + BladeDamage( hit ) >= Health );
	}

	internal bool Apply( SkinnedModelRenderer renderer, DamageInfo hit, Vector3 forward, Vector3 center, ref float damage, string blood )
	{
		if ( !Breaks( hit, forward, center, damage, out var crush ) )
		{
			if ( forward.Dot( (hit.Position - center).Normal ) > -0.2f ) damage += BladeDamage( hit );
			return false;
		}
		var bone = renderer.Model.Bones.GetBone( "Bip01 Head" );
		if ( bone is null || !renderer.TryGetBoneTransform( bone, out var pose ) ) return false;
		var position = pose.Position;
		if ( !crush )
		{
			var part = new GameObject( false, "Severed cow head" ) { WorldTransform = pose.WithRotation( Rotation.LookAt( -pose.Rotation.Up ) ), NetworkMode = NetworkMode.Object };
			var visual = part.AddComponent<ModelRenderer>();
			visual.Model = Sandbox.Model.Load( Model );
			if ( renderer.Materials.GetOverride( 0 ) is { } skin ) visual.Materials.SetOverride( 0, skin );
			part.AddComponent<ModelCollider>().Model = visual.Model;
			var rigidbody = part.AddComponent<Rigidbody>();
			part.Enabled = true;
			rigidbody.Velocity = Sandbox.Npcs.BaseNpc.GetVelocity( renderer.GameObject.Root ) + Vector3.Random.Normal * (200 * Units.InchesPerUnit);
			part.NetworkSpawn();
		}
		var wound = renderer.GameObject.AddComponent<CowNeckStump>();
		wound.Stump = Stump;
		if ( crush && BurstSound is not null ) MountedPawn.PlaySoundAt( BurstSound, position );
		if ( blood is not null ) PawnBlood.CowHeadHit( blood, crush ? Burst : null, position, renderer.GameObject.Root );
		return true;
	}
}

public sealed class CowCorpseHead : Component, Component.IDamageable
{
	[Property] public CowHeadWound Settings { get; set; }
	[Property] public string Blood { get; set; }
	internal float Damage;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || hit.Damage <= 0 || GetComponent<CowNeckStump>().IsValid() ) return;
		var renderer = GetComponent<SkinnedModelRenderer>();
		Settings.Apply( renderer, hit, WorldRotation.Forward, renderer.Bounds.Center, ref Damage, Blood );
	}
}

public sealed class CowNeckStump : Component
{
	[Property] public string Stump { get; set; }

	protected override void OnStart()
	{
		var renderer = GetComponent<SkinnedModelRenderer>();
		renderer.CreateBoneObjects = true;
		if ( renderer.GetBoneObject( "Bip01 Head" ) is not { } head || renderer.GetBoneObject( "Bip01 Neck" ) is not { } neck ) return;
		var stump = new GameObject( neck, true, "Cow neck stump" ) { NetworkMode = NetworkMode.Never };
		var visual = stump.AddComponent<ModelRenderer>();
		visual.Model = Sandbox.Model.Load( Stump );
		if ( renderer.Materials.GetOverride( 0 ) is { } skin ) visual.Materials.SetOverride( 0, skin );
		head.Flags |= GameObjectFlags.ProceduralBone;
		head.LocalScale = Vector3.One * 0.0001f;
	}
}
