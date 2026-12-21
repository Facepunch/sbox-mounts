using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private readonly List<(string Name, GameObject Part, bool Wall)> rotatingParts = [];

	private void AddHipnoticRotator( BSP.Entity entity, GameObject world )
	{
		if ( entity.GetString( "target" ) is not { Length: > 0 } target ) return;
		var pivot = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
			{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
		RotatingBrush controller;
		if ( entity.TypeName == "func_clock" )
		{
			var clock = pivot.AddComponent<Clock>();
			var direction = MoveDirection( entity );
			clock.Axis = new Angles( -direction.y, -direction.z, -direction.x );
			float period = entity.GetFloat( "count" );
			clock.Period = period > 0 ? period : 60;
			clock.StartTurns = entity.GetFloat( "cnt" ) / 12;
			Wire( entity.GetString( "event" ), entity.GetString( "killtarget" ), entity.GetFloat( "delay" ), action => clock.OnRevolution = action );
			controller = clock;
		}
		else if ( entity.TypeName == "func_rotate_door" )
		{
			var door = pivot.AddComponent<RotatingDoor>();
			door.OpenAngles = entity.Angles;
			float seconds = entity.GetFloat( "speed" );
			door.Duration = seconds > 0 ? seconds : 2;
			door.StayOpen = (entity.SpawnFlags & 1) != 0;
			var sounds = entity.GetInt( "sounds" ) switch
			{
				0 or 1 => ("winch2", "drclos4"),
				2 => ("airdoor1", "airdoor2"),
				3 => ("basesec1", "basesec2"),
				_ => (null, null)
			};
			if ( sounds.Item1 is not null )
			{
				door.MoveSound = BuildSoundEvent( $"sound/doors/{sounds.Item1}.wav" );
				door.StopSound = BuildSoundEvent( $"sound/doors/{sounds.Item2}.wav" );
			}
			RegisterInput( entity.TargetName, door, nameof( door.Activate ) );
			controller = door;
		}
		else if ( entity.TypeName == "func_rotate_train" )
		{
			var train = pivot.AddComponent<RotatingTrain>();
			SoundEvent Sample( string name ) => string.IsNullOrEmpty( name ) ? null : BuildSoundEvent( $"sound/{name}" );
			bool standard = entity.GetInt( "sounds" ) == 1;
			train.MoveSound = Sample( entity.GetString( "noise1" ) ?? (standard ? "plats/train1.wav" : null) );
			train.StopSound = Sample( entity.GetString( "noise" ) ?? (standard ? "plats/train2.wav" : null) );
			var nodes = ReadRoute( entity.GetString( "path" ), e => e, out var loop );
			train.Stops = nodes.Select( e => new RotatingTrain.Stop( e.Position, e.Angles, e.GetAngles( "rotate" ),
				e.SpawnFlags, e.GetFloat( "speed" ), e.GetFloat( "wait" ), e.GetFloat( "dmg" ),
				Sample( e.GetString( "noise1" ) ), Sample( e.GetString( "noise" ) ), null ) ).ToArray();
			for ( int i = 0; i < nodes.Length; i++ )
			{
				int index = i;
				Wire( nodes[i].GetString( "event" ), null, 0, action => train.Stops[index] = train.Stops[index] with { OnLeave = action } );
			}
			train.Loop = loop;
			train.Speed = entity.GetFloat( "speed", 100f );
			train.AutoStart = string.IsNullOrEmpty( entity.TargetName );
			RegisterInput( entity.TargetName, train, nameof( train.Activate ) );
			controller = train;
		}
		else
		{
			var motor = pivot.AddComponent<Rotator>();
			motor.DegreesPerSecond = entity.GetAngles( "rotate" );
			motor.RampSeconds = entity.GetFloat( "speed" );
			int flags = entity.SpawnFlags;
			motor.StartOn = (flags & 2) != 0;
			motor.CanStop = (flags & 1) != 0;
			RegisterInput( entity.TargetName, motor, nameof( motor.Activate ) );
			controller = motor;
		}
		float damage = entity.GetFloat( "dmg" );
		controller.ContactDamage = controller is RotatingDoor && damage == 0 ? 2 : System.Math.Max( damage, 0 );
		RegisterRemoval( entity.TargetName, controller );
		wiring.Add( () =>
		{
			foreach ( var (name, part, wall) in rotatingParts )
			{
				if ( name != target || !part.IsValid() ) continue;
				if ( wall )
				{
					part.NetworkMode = NetworkMode.Object;
					controller.Walls.Add( part );
					if ( part.GetComponent<WallContact>() is { } contact ) contact.Controller = controller;
				}
				else part.SetParent( pivot, true );
			}
		} );
	}
}
