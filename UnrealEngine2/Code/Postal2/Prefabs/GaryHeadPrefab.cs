using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class GaryHeadPrefab( string mesh, float radius, float speed, float maximum, float spin, GaryHead.Guidance guidance,
	string trail, string blast, string laugh, string burn ) : Base.WorldModelPrefab( $"models/{mesh}.vmdl", null )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		root.AddComponent<SphereCollider>().Radius = radius;
		var head = root.AddComponent<GaryHead>();
		head.Speed = speed;
		head.MaximumSpeed = maximum;
		head.Spin = spin;
		head.Radius = radius;
		head.Seeking = guidance;
		head.Blast = GameObject.GetPrefab( $"mount://{Host.Ident}/effects/{blast}.prefab" );
		var fire = GameObject.GetPrefab( $"mount://{Host.Ident}/{trail}" ).Clone( Transform.Zero, root );
		fire.NetworkMode = NetworkMode.Snapshot;
		head.FlightAudio = new GameObject( root, false, "Flight audio" );
		foreach ( var path in new[] { laugh, burn } )
			head.FlightAudio.AddComponent<SoundPointComponent>().SoundEvent = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{path}" );
	}
}
