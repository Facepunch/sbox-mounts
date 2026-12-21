namespace Quake;

partial class MapBuilder
{
	private void AddContinuousRotator( BSP.Entity entity, GameObject pivot, Model model, Vector3 center )
	{
		var origin = entity.GetVector( "pos2" );
		pivot.WorldPosition = origin == Vector3.Zero ? entity.Position : origin;
		pivot.NetworkMode = NetworkMode.Object;
		var mesh = new GameObject( pivot, true, "Brush" ) { LocalPosition = center };
		mesh.AddComponent<ModelRenderer>().Model = model;
		int flags = entity.SpawnFlags;
		if ( (flags & 4) != 0 )
		{
			mesh.Tags.Add( "world" );
			mesh.AddComponent<ModelCollider>().Model = model;
		}

		var motor = pivot.AddComponent<Mods.Hipnotic.Rotator>();
		var velocity = entity.GetAngles( "avelocity" );
		motor.DegreesPerSecond = velocity == default ? new Angles( 0, 30, 0 ) : velocity;
		motor.RampSeconds = entity.GetFloat( "delay" );
		motor.StartOn = (flags & 1) == 0;
		motor.CanStop = true;
		RegisterInput( entity.TargetName, motor, nameof( motor.Activate ) );
		RegisterRemoval( entity.TargetName, motor );
	}
}
