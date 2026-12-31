using Sandbox;
using static ShadowsOfTheEmpire.LevelData;

namespace ShadowsOfTheEmpire;

public sealed class EchoFloor : Component
{
	[Property] public int Region { get; set; }
}

// One local gameplay view. Only the mount's material-mask-4 shader consumes
// these scene attributes, including renderers created after the last blend.
public sealed class EchoView : Component
{
	[Property] public string SourcePath { get; set; }
	public int Region { get; private set; }
	FootScene source;
	FogMap profiles;
	FogView view;
	TrainRun train;
	PlayerController player;
	CameraComponent camera;
	float saved, applied;
	bool ownsClip, bound;
	FogCommand command;
	Vector4 color, range;

	void ResetView()
	{
		profiles = source.Profiles;
		view = profiles.NewView();
		Region = source.Start.Region;
		command = view.Advance( Region, source.Start.EyeZ, 0 );
	}

	protected override void OnPreRender()
	{
		if ( Scene.IsEditor ) return;
		var currentCamera = Scene.Camera;
		if ( !currentCamera.IsValid() ) { ReleaseClip(); return; }
		if ( EchoEncounter.ForScene( Scene ) is { Level: 5, MessageSlot: >= 22 and <= 24 } encounter &&
			ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) != "False" )
			EchoBase.Messages?.Draw( currentCamera, encounter.MessageSlot );
		var previous = command;
		float units = PcMeshes.Scale;
		if ( string.IsNullOrEmpty( SourcePath ) )
		{
			if ( !train.IsValid() ) train = GetComponent<TrainRun>();
			if ( !train.IsValid() ) { Release(); return; }
			units = TrainRun.Units;
			command = FogCommand.Train( train.FogCheckpoint );
		}
		else
		{
			if ( source?.Profiles == null )
			{
				source = Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( SourcePath ) as FootScene;
				if ( source?.Profiles == null ) { Release(); return; }
			}
			if ( profiles != source.Profiles ) ResetView();
			if ( !player.IsValid() || !player.Active || player.IsProxy )
			{
				if ( player is not null ) ResetView();
				player = null;
				foreach ( var candidate in Scene.GetAllComponents<PlayerController>() )
					if ( candidate.Active && !candidate.IsProxy ) { player = candidate; break; }
			}
			if ( player.IsValid() )
			{
				if ( GetComponent<SewerWater>() is {} water && water.TryView( player, out var wetRegion, out var wetCommand ) )
				{
					Region = wetRegion;
					command = wetCommand;
				}
				else
				{
					if ( GetComponent<SewerScripts>() is { Level: 26 or 27 } palace )
					{
						int current = palace.RegionOf( player, Region );
						if ( current >= 0 ) Region = current;
					}
					else if ( player.GroundObject.IsValid() && player.GroundObject.GetComponent<EchoFloor>() is {} floor )
						Region = floor.Region;
					command = view.Advance( Region, player.EyePosition.z / units, Time.Delta );
				}
			}
		}

		if ( camera != currentCamera )
		{
			ReleaseClip();
			camera = currentCamera;
			saved = camera.ZFar;
		}
		// A disabled profile leaves the last PC far plane in place.
		if ( command.Enabled && (!ownsClip || (camera.ZFar == applied && command.Far != previous.Far)) )
		{
			applied = (profiles?.CameraFar( command.Far ) ?? command.Far) * units;
			camera.ZFar = applied;
			ownsClip = true;
		}
		// Camera distance is independent of the W-fog constants.
		if ( bound && command.R == previous.R && command.G == previous.G && command.B == previous.B &&
			command.Start == previous.Start && command.End == previous.End ) return;
		color = new Vector4( command.R / 255f, command.G / 255f, command.B / 255f, command.Enabled ? 1f : 0f );
		range = new Vector4( command.Start * units, command.End * units, 0, 0 );
		Scene.RenderAttributes.Set( "SoteRange", range );
		Scene.RenderAttributes.Set( "SoteFog", color );
		bound = true;
	}

	void ReleaseClip()
	{
		if ( ownsClip && camera.IsValid() && camera.ZFar == applied ) camera.ZFar = saved;
		camera = null;
		ownsClip = false;
	}

	void Release()
	{
		ReleaseClip();
		if ( bound && Scene.RenderAttributes.GetVector4( "SoteFog" ) == color &&
			Scene.RenderAttributes.GetVector4( "SoteRange" ) == range )
		{
			Scene.RenderAttributes.Set( "SoteFog", Vector4.Zero );
			Scene.RenderAttributes.Set( "SoteRange", Vector4.Zero );
		}
		bound = false;
		profiles = null;
		view = null;
		player = null;
		source = null;
		train = null;
	}

	protected override void OnDisabled() => Release();
}
