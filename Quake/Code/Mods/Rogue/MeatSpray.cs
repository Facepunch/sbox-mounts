namespace Quake.Mods.Rogue;

[Library]
internal static class MeatSpray
{
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Emit( Model model, Vector3 position, Vector3 velocity )
	{
		if ( Application.IsHeadless || model is not { IsError: false } ) return;
		var part = new GameObject( true, "Meat spray" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		part.Tags.Add( "debris", "nocollide_props" );
		part.AddComponent<TrailModelRenderer>().Model = model;
		part.AddComponent<BoxCollider>().Scale = Vector3.One;
		var body = part.AddComponent<Rigidbody>();
		body.Velocity = velocity + Vector3.Up * Game.Random.Float( 250, 300 );
		body.AngularVelocity = new Vector3( 3000, 1000, 2000 ) * (System.MathF.PI / 180);
		part.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 1;
	}
}
