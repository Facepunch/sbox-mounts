using System;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

public sealed partial class WheelchairDrive
{
	const string ChairModel = "models/player_sick.mdl";

	SkinnedModelRenderer _chair;
	IReadOnlyList<StudioSequence> _sequences;
	string _lastMotion;
	int _lastPushCycle;

	void UpdatePresentation()
	{
		if ( !_chair.IsValid() && !CreatePresentation() ) return;

		_chair.Enabled = Controller.IsProxy || Controller.ThirdPerson;
		_chair.WorldRotation = Rotation.FromYaw( Heading );
		if ( _sequences.FirstOrDefault( entry => entry.Name == Sequence ) is not { } clip ) return;

		var motionTime = (float)SequenceTime;
		var loop = clip.Name != "reload";
		if ( _chair.Animation.IsValid )
		{
			var position = loop ? (motionTime % clip.Duration) / clip.Duration : Math.Min( motionTime / clip.Duration, 1 );
			_chair.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, clip.Name );
			_chair.Animation.Parameters.Set( clip.TimeParameter, position );
		}

		if ( _lastMotion != clip.Name )
		{
			_lastMotion = clip.Name;
			_lastPushCycle = -1;
		}
		if ( clip.Name is not ("forward" or "back") ) return;

		var contact = PushContact( clip.Name );
		var cycle = (int)MathF.Floor( (motionTime - contact) / clip.Duration );
		if ( cycle <= _lastPushCycle ) return;
		_lastPushCycle = cycle;
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is GameMount mount )
			NpcAudio.Play( mount.NpcAudio.Find( "player/wheelchair/wheelchair_move" ), WorldPosition, attenuation: 0.8f );
	}

	bool CreatePresentation()
	{
		if ( !TryLoadModel( out var model, out var loader ) ) return false;
		loader.EnsureNpcAnimations();

		var go = new GameObject( GameObject, false, "Wheelchair and rider" ) { NetworkMode = NetworkMode.Never };
		_chair = go.AddComponent<SkinnedModelRenderer>();
		_chair.Model = model;
		_chair.SetBodyGroup( "studio", 0 );
		_chair.UseAnimGraph = true;
		_sequences = loader.Sequences;
		_chair.Animation.Graph = loader.AnimationGraphs.GetGraph( _sequences.ToArray() );
		go.Enabled = true;
		return true;
	}

	internal void Park( GameObject parent )
	{
		if ( !TryLoadModel( out var model, out _ ) ) return;
		var go = new GameObject( parent, false, "Parked wheelchair" )
		{
			NetworkMode = NetworkMode.Object,
			WorldPosition = WorldPosition,
			WorldRotation = Rotation.FromYaw( Heading ),
			IsStatic = true
		};
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.SetBodyGroup( "studio", 1 );
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}

	internal bool TryLeaveDeathPose( MapState map )
	{
		if ( !Riding || Scenario != map || !TryLoadModel( out var model, out _ ) ) return false;

		var go = new GameObject( map.GameObject, false, "Wheelchair death" )
		{
			NetworkMode = NetworkMode.Object,
			WorldPosition = WorldPosition,
			WorldRotation = Rotation.FromYaw( Heading )
		};
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.SetBodyGroup( "studio", 0 );

		var death = go.AddComponent<WheelchairDeath>();
		death.Scenario = map;
		death.Viewer = (Controller.Network.Owner ?? Connection.Local)?.Id ?? Guid.Empty;
		death.CameraPose = CalculateEyeTransform();
		death.Sequence = Sequence;
		death.Elapsed = SequenceTime;
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
		DeathHandled = true;
		Exit();
		return true;
	}

	internal static bool TryLoadModel( out Model model, out ModelLoader loader )
	{
		model = null;
		loader = null;
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is not GameMount mount ||
			mount.FindMountPath( ChairModel ) is not { } relative ) return false;

		var path = $"mount://cof/{relative}.vmdl";
		loader = mount.GetByPath( path ) as ModelLoader;
		if ( loader is null ) return false;
		model = Model.Load( path );
		return model is { IsError: false };
	}

	void RemovePresentation()
	{
		if ( _chair.IsValid() ) _chair.GameObject.Destroy();
		_chair = null;
		_lastMotion = null;
	}
}
