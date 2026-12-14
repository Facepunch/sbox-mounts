using Sandbox.Rendering;

namespace Quake.Mods.MachineGames;

[Hide]
public sealed class ScreenShake : Component, ICameraModifier
{
	[Property] public float Duration { get; set; }
	[Property] public float Strength { get; set; }
	[Property] public string StartSound { get; set; }
	[Property] public string EndSound { get; set; }

	private TimeSince elapsed;
	private int sample = -1;
	private Rotation offset;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void Activate()
	{
		if ( Application.IsHeadless ) return;
		elapsed = 0;
		sample = 0;
		offset = Rotation.Identity;
		MapAudio.PlayLocal( StartSound, WorldPosition, 1 );
	}

	protected override void OnUpdate()
	{
		if ( sample < 0 ) return;
		if ( GetComponentInParent<LevelTransition>() is { Intermission: true } )
		{
			sample = -1;
			return;
		}
		if ( elapsed >= Duration )
		{
			sample = -1;
			MapAudio.PlayLocal( EndSound, WorldPosition, 1 );
			return;
		}
		int step = (int)(elapsed * 20);
		if ( step == sample ) return;
		sample = step;
		float strength = Strength * (3 * elapsed / Duration).Clamp( 0, 1 );
		offset = Rotation.From( Game.Random.Float( 0, 1 ) * strength, Game.Random.Float( -1, 1 ) * strength, Game.Random.Float( 0, 1 ) * strength );
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( sample >= 0 && camera == Scene.Camera ) view.Rotation *= offset;
	}
}
