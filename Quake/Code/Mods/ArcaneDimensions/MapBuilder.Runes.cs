namespace Quake;

partial class MapBuilder
{
	private readonly bool arcaneDimensions = PakDir.Equals( "ad", System.StringComparison.OrdinalIgnoreCase )
		|| Host.FileExists( PakDir, "ad_1_8.def" );

	private void AddRuneCheck( BSP.Entity entity, GameObject volume )
	{
		var flags = entity.SpawnFlags;
		var check = volume.AddComponent<Mods.ArcaneDimensions.RuneCheck>();
		check.Progress = runes;
		check.Mask = flags & 15;
		check.Once = entity.GetFloat( "wait" ) < 0;
		var trigger = volume.AddComponent<MapTrigger>();
		trigger.Wait = entity.GetFloat( "waitmin", 1f );
		trigger.ShootHealth = entity.GetFloat( "health" );
		if ( entity.Angles != default ) trigger.TouchDirection = MoveDirection( entity );
		volume.GetComponent<BoxCollider>().Enabled = (flags & 64) == 0;
		trigger.OnTriggered = new Doo { Body = [Invoke( check, nameof( check.Activate ), true )] };
		RegisterInput( entity.TargetName, trigger, nameof( trigger.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, trigger );

		if ( entity.GetString( "target" ) is { } target )
		{
			check.Combined = true;
			Wire( target, null, 0, action => check.OnMatch = action );
			return;
		}

		for ( int i = 0; i < 4; i++ )
		{
			int index = i;
			Wire( entity.GetString( $"noise{i + 1}" ), null, 0, action => check.PerRune[index] = action );
		}
	}
}
