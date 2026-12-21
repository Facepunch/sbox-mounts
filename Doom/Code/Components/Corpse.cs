namespace Doom;

public sealed class Corpse : Component
{
	internal string PrefabPath;
	internal GameObject ParentObject;
	internal BossFloor BossFloor;
	internal TimeUntil Ready;
	private TimeUntil? finish;
	private SpriteRenderer renderer;
	private SpriteInstance animation;

	protected override void OnStart()
	{
		renderer = GetComponent<SpriteRenderer>();
		if ( !renderer.IsValid() || Application.IsHeadless ) return;
		renderer.PlaybackSpeed = 0;
		animation = new SpriteInstance( renderer.Sprite );
		animation.Play( Rising ? "raise" : SpriteLoader.DeathAnimation );
	}

	protected override void OnUpdate()
	{
		if ( animation is null || animation.IsFinished ) return;
		animation.Update( Time.Delta );
		if ( renderer.CurrentFrameIndex != animation.CurrentFrameIndex )
			renderer.CurrentFrameIndex = animation.CurrentFrameIndex;
	}

	[Sync( SyncFlags.FromHost ), Change( nameof( OnRising ) )] private bool Rising { get; set; }

	internal static (string Frames, int Tics) RaiseSequence( int id ) => id switch
	{
		3004 => ("KJIH", 5),
		9 => ("LKJIH", 5),
		65 => ("NMLKJIH", 5),
		84 => ("MLKJI", 5),
		3001 => ("MMMMLLLLKKKJJJIII", 2),
		3002 or 58 => ("NMLKJI", 5),
		3005 => ("LKJIHG", 8),
		3003 or 69 => ("ONMLKJI", 8),
		66 => ("QPONML", 5),
		67 => ("RQPONMLK", 5),
		68 => ("PONMLKJ", 5),
		_ => LegacyOfRust.Actors.RaiseSequence( id )
	};

	internal bool TryRaise( ArchVile healer )
	{
		if ( Rising || Ready > 0 || PrefabPath is null ) return false;
		var prefab = GameObject.GetPrefab( PrefabPath );
		if ( !Fits( prefab ) || GetComponent<SpriteRenderer>()?.Sprite?.GetAnimation( "raise" ) is not { FrameRate: > 0 } anim ) return false;
		Rising = true;
		finish = anim.Frames.Count / anim.FrameRate;
		MapAudio.Play( healer.RaiseSound, WorldPosition );
		return true;
	}

	private bool Fits( GameObject prefab )
	{
		if ( !prefab.IsValid() || prefab.GetComponent<BoxCollider>() is not { } hull ) return false;
		var hit = Scene.Trace.Box( Monster.Hull( hull ).Grow( -0.5f ), WorldPosition, WorldPosition )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return !hit.StartedSolid && !hit.Hit;
	}

	private void OnRising( bool before, bool rising )
	{
		if ( GetComponent<SpriteRenderer>() is not { } sprite ) return;
		var sequence = rising ? "raise" : SpriteLoader.DeathAnimation;
		sprite.PlayAnimation( sequence );
		animation?.Play( sequence, restart: true );
		if ( !rising )
		{
			sprite.CurrentFrameIndex = sprite.CurrentAnimation.Frames.Count - 1;
			if ( animation is not null ) animation.CurrentFrameIndex = sprite.CurrentFrameIndex;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( finish is not { } delay || delay > 0 ) return;
		finish = null;
		var prefab = GameObject.GetPrefab( PrefabPath );
		if ( !Fits( prefab ) ) { Rising = false; return; }
		var monster = prefab.Clone( WorldTransform );
		if ( ParentObject.IsValid() ) monster.SetParent( ParentObject, true );
		if ( monster.GetComponent<SpriteRenderer>() is { } sprite ) SectorTint.Copy( GetComponent<SpriteRenderer>(), sprite );
		if ( monster.GetComponent<FloorBoss>() is { } boss ) boss.BossFloor = BossFloor;
		if ( Networking.IsActive ) monster.NetworkSpawn();
		GameObject.Destroy();
	}
}
