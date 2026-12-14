namespace Quake;

internal static class Gib
{
	internal static GameObject Throw( Model model, Transform transform, float health, NetworkMode networkMode )
	{
		var part = new GameObject( true, "Gib" ) { WorldTransform = transform, NetworkMode = networkMode };
		part.Tags.Add( "debris", "nocollide_props" );
		part.AddComponent<TrailModelRenderer>().Model = model;
		var hull = part.AddComponent<BoxCollider>();
		hull.Scale = model.Bounds.Size;
		hull.Center = model.Bounds.Center;
		var body = part.AddComponent<Rigidbody>();
		body.Velocity = new Vector3( Game.Random.Float( -100, 100 ), Game.Random.Float( -100, 100 ), Game.Random.Float( 200, 300 ) )
			* (health > -50 ? 0.7f : health > -200 ? 2f : 10f);
		body.AngularVelocity = new Vector3( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() ) * (600 * System.MathF.PI / 180);
		return part;
	}
}
