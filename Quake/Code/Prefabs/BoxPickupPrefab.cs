namespace Quake;

internal abstract class BoxPickupPrefab( string game, string box, string title, Vector3? touchCenter = null ) : BoxPrefab( game, box, title, pickup: true )
{
	protected sealed override bool ConfigureBox( GameObject go, string directory )
	{
		go.AddComponent<Rigidbody>();
		AddTrigger( go, touchCenter ?? new Vector3( 16, 16, 28 ) );
		go.AddComponent<TouchSupply>();
		return Configure( go, directory );
	}

	internal static void AddTrigger( GameObject owner, Vector3 center )
	{
		var trigger = owner.AddComponent<BoxCollider>();
		trigger.Center = center;
		trigger.Scale = new Vector3( 32, 32, 56 );
		trigger.IsTrigger = true;
	}

	protected abstract bool Configure( GameObject go, string directory );
}
