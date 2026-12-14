namespace Quake;

partial class MapBuilder
{
	private void AddSecretDoor( GameObject go, BSP.Entity entity, BSP.Model model )
	{
		int flags = entity.SpawnFlags;
		var rotation = entity.Rotation;
		var side = (flags & 4) != 0 ? -rotation.Up : (flags & 2) != 0 ? -rotation.Right : rotation.Right;
		var size = model.Maxs - model.Mins + Vector3.One * 2;
		float Distance( string key, Vector3 axis )
		{
			float value = entity.GetFloat( key );
			return value == 0 ? System.MathF.Abs( Vector3.Dot( size, axis ) ) : value;
		}

		var closed = go.WorldPosition;
		var corner = closed + side * Distance( "t_width", side );
		var open = corner + rotation.Forward * Distance( "t_length", rotation.Forward );
		float wait = entity.GetFloat( "wait" );
		go.NetworkMode = NetworkMode.Object;
		var mover = go.AddComponent<Train>();
		mover.Speed = 50;
		mover.RestartAtEnd = (flags & 1) == 0;
		mover.Route = mover.RestartAtEnd
			? [new( closed, 0 ), new( corner, 1 ), new( open, wait <= 0 ? 5 : wait ), new( corner, 1 ), new( closed, -1 )]
			: [new( closed, 0 ), new( corner, 1 ), new( open, -1 )];

		var door = go.AddComponent<SecretDoor>();
		door.Mover = mover;
		door.Shootable = string.IsNullOrEmpty( entity.TargetName ) || (flags & 16) != 0;
		var sounds = entity.GetInt( "sounds" ) switch
		{
			1 => ("latch2", "winch2", "drclos4"),
			2 => ("airdoor2", "airdoor1", "airdoor2"),
			0 or 3 => ("basesec2", "basesec1", "basesec2"),
			_ => default
		};
		if ( sounds.Item1 is not null )
		{
			door.LatchSound = Host.AssetPath( PakDir, $"sound/doors/{sounds.Item1}.wav", "vsnd" );
			mover.MoveSound = BuildSoundEvent( $"sound/doors/{sounds.Item2}.wav" );
			mover.StopSound = BuildSoundEvent( $"sound/doors/{sounds.Item3}.wav" );
		}
		Wire( entity, action => door.OnOpen = action );
		RegisterInput( entity.TargetName, door, nameof( door.Activate ), passUser: true );
	}
}
