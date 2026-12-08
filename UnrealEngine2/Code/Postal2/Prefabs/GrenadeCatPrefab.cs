using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class GrenadeCatPrefab( string model, string graph, float radius, float height, float speed, float acceleration,
	int health, float fuse, string thrownSound, string skin, string grenadeModel ) : Base.WorldModelPrefab( model, [ $"materials/{skin}.vmat" ], skinned: true )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		string mount = $"mount://{Host.Ident}";
		root.NetworkMode = NetworkMode.Object;
		var cat = root.AddComponent<GrenadeCat>();
		cat.Visual = (SkinnedModelRenderer)renderer;
		cat.Visual.UseAnimGraph = true;
		cat.Visual.Animation.Graph = Graph.Load( $"{mount}/{graph}" );
		cat.Visual.CreateBoneObjects = true;
		cat.Payload = new GameObject( cat.Visual.GetBoneObject( "Bip01 Pelvis" ), true, "Grenade" )
		{
			LocalTransform = new( Vector3.Left * 2 * Units.InchesPerUnit, Rotation.FromPitch( -90 ), 0.9f )
		};
		cat.Payload.AddComponent<ModelRenderer>().Model = Model.Load( $"{mount}/models/{grenadeModel}.vmdl" );
		root.AddComponent<BoxCollider>().Scale = new Vector3( radius, radius, height ) * (2 * Units.InchesPerUnit);
		var body = root.GetOrAddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		body.Locking = new() { Pitch = true, Roll = true };
		body.LinearDamping = 0;
		cat.Speed = speed * Units.InchesPerUnit;
		cat.Acceleration = acceleration * Units.InchesPerUnit;
		cat.Health = health;
		cat.Fuse = fuse;
		cat.Explosion = GameObject.GetPrefab( $"{mount}/effects/FX/GrenadeExplosion.prefab" );
		root.AddComponent<SoundPointComponent>().SoundEvent = GameResource.Load<SoundEvent>( $"{mount}/{thrownSound}" );
	}
}
