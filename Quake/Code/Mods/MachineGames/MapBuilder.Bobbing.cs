namespace Quake;

partial class MapBuilder
{
	private void AddBobbingBrush( BSP.Entity entity, GameObject go, Model model, Vector3 center )
	{
		go.NetworkMode = NetworkMode.Object;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		float alpha = entity.GetFloat( "alpha" );
		if ( alpha > 0 ) renderer.Tint = Color.White.WithAlpha( alpha );
		int flags = entity.SpawnFlags;
		if ( (flags & 1) == 0 )
		{
			go.Tags.Add( "world" );
			go.AddComponent<ModelCollider>().Model = model;
		}

		var bob = go.AddComponent<BobbingBrush>();
		bob.Center = center;
		var offset = entity.GetVector( "dest" );
		bob.SineOffset = offset == Vector3.Zero ? Vector3.Up * 64 : offset;
		bob.CosineOffset = entity.GetVector( "dest2" );
		bob.Period = entity.GetNonZeroFloat( "wait", 10 );
		bob.StartPhase = entity.GetFloat( "delay" );
		bob.StartOn = (flags & 2) != 0;
		RegisterInput( entity.TargetName, bob, nameof( bob.Toggle ) );
		RegisterRemoval( entity.TargetName, bob );
	}
}
