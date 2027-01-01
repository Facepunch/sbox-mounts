namespace GoldSrc.HalfLife;

[Hide]
public sealed class StudioWeaponView : BaseWeaponModel
{
	IReadOnlyList<StudioSequence> _clips;
	StudioSequence _current;
	TimeSince _elapsed;
	float _idleAfter;
	float _playbackRate = 1;
	bool _loop;
	internal float RemainingIdleTime
	{
		get => System.MathF.Max( 0, _idleAfter - _elapsed );
		set => _idleAfter = _elapsed + value;
	}
	readonly StudioSequenceEvents _sequenceEvents = new();
	GameMount _mount;
	ModelLoader _loader;
	bool _mirrored;

	internal void Initialize( StudioWeapon weapon, ModelLoader loader, GameMount mount )
	{
		_loader = loader;
		_mirrored = weapon.MirrorViewModel;
		_clips = loader.Sequences;
		_weapon = weapon;
		_mount = mount;
		Renderer.UseAnimGraph = true;
		Renderer.Animation.Graph = loader.AnimationGraphs.GetGraph( _clips.ToArray() );
		OnDeploy();
	}

	internal bool Play( string name, bool holdLastFrame = false, float? idleAfter = null, bool fitToIdle = false )
	{
		name = _mount.WeaponSequence( _weapon, name );
		StudioSequence sequence = null;
		for ( int i = 0; i < _clips.Count; i++ )
		{
			if ( !string.Equals( _clips[i].Name, name, System.StringComparison.OrdinalIgnoreCase ) ) continue;
			sequence = _clips[i];
			break;
		}
		if ( sequence is null ) return false;
		_current = sequence;
		_idleAfter = holdLastFrame ? float.PositiveInfinity : idleAfter ?? sequence.Duration;
		_playbackRate = fitToIdle && idleAfter is > 0 ? sequence.Duration / idleAfter.Value : 1;
		_loop = !fitToIdle && idleAfter > sequence.Duration && (sequence.Description.Flags & (int)Mdl.SequenceFlags.Looping) != 0;
		_elapsed = 0;
		_sequenceEvents.Reset( _current, 0, true );
		return true;
	}

	StudioWeapon _weapon;

	public override void OnDeploy() => Play( _weapon.DeploySequence );
	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null ) =>
		Play( _weapon.ShotSequence, idleAfter: _weapon.IdleAfterShot );
	public override void OnReloadStart() =>
		Play( _weapon.ReloadSequence, idleAfter: _weapon.IdleAfterReloadStart, fitToIdle: _weapon.FitReloadAnimation );

	protected override void OnUpdate()
	{
		if ( _mirrored != _weapon.MirrorViewModel && _loader.ForView( _weapon.MirrorViewModel ) is { } loader &&
			Model.Load( loader.Path ) is { IsError: false } model )
		{
			_loader = loader;
			_mirrored = _weapon.MirrorViewModel;
			_clips = loader.Sequences;
			Renderer.Model = model;
			Renderer.Animation.Graph = loader.AnimationGraphs.GetGraph( _clips.ToArray() );
		}

		if ( Scene.Camera.IsValid() ) WorldTransform = Scene.Camera.WorldTransform.WithScale( _mirrored ? new Vector3( 1, -1, 1 ) : Vector3.One );
		if ( _current is null || !Renderer.Animation.IsValid ) return;
		var time = (float)_elapsed * _playbackRate;
		if ( _loop ) time %= _current.Duration;
		_sequenceEvents.Update( _mount.NpcAudio, Renderer, time, _loop );
		if ( _elapsed >= _idleAfter && !_weapon.IsReloading && _weapon.CanIdle )
		{
			_weapon.PlayIdle( this );
			time = (float)_elapsed * _playbackRate;
		}
		Renderer.Animation.Parameters.Set( StudioAnimationGraphs.StateParameter, _current.Name );
		Renderer.Animation.Parameters.Set( _current.TimeParameter, System.MathF.Min( 1, time / _current.Duration ) );
	}
}
