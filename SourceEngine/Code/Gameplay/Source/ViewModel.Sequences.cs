using System;

namespace Source1;

public partial class SourceViewModel
{
	WeaponClips _clips;
	WeaponClips _plainClips;
	WeaponClips _deployedClips;
	string _deployClip, _undeployClip, _deployedFire;
	WeaponClips _silencedClips;

	string BeltClip( string[] clips ) => _weapon is { UsesPrimaryClip: true, Clip1: >= 0 } && _weapon.Clip1 < clips.Length ? clips[_weapon.Clip1] : null;
	string IdleClip => (_weapon as Weapon)?.SelectIdleClip( _clips ) ?? BeltClip( _clips.BeltIdle ) ?? _weapon switch
	{
		{ UsesPrimaryClip: true, Clip1: 1 } when _clips.SingleRoundIdle is { } one => one,
		Weapon { UseEmptyIdle: true } or { UsesPrimaryClip: true, Clip1: 0 } => _clips.EmptyIdle ?? _clips.Idle,
		_ => _clips.Idle
	};
	string DrawClip => (_weapon as Weapon)?.SelectDrawClip()
		?? (_clips.EmptyDraw is { } draw && _weapon is (Weapon { UseEmptyIdle: true } or { UsesPrimaryClip: true, Clip1: 0 }) ? draw : _clips.Draw);

	(string Name, bool Loop)[] _choices = [];
	static readonly string[] Crouch = ["crouch"];
	readonly Dictionary<string, string> _crouched = [];
	readonly Dictionary<string, string> _crouchedBase = [];
	string _sprintClip, _sprintRaise;

	internal virtual bool UsesAdditiveActions => false;
	protected virtual string ActionLayerActivity( string activity ) => null;

	internal virtual SourceModelSequenceData[] ActionVariants( ModelSequences lookup, ModelClips clips, string name )
	{
		if ( lookup.Get( name )?.Activity is not { } activity || ActionLayerActivity( activity ) is not { } layer ) return [];
		return lookup.WithActivity( layer ).Where( sequence => clips.ContainsKey( sequence.Name ) ).ToArray();
	}
	protected virtual IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences ) => [];
	protected virtual string IdleInteraction( string current, bool idle, float elapsed ) => null;
	internal virtual AnimationPlayer CreatePlayer( ModelSequences sequences, string idle ) => new();
	internal virtual void UpdatePoseParameters( AnimationPlayer player ) { }

	void ConfigureSequences()
	{
		var model = Renderer.Model;
		if ( _configuredModel == model ) return;
		// Held effects can attach before the first animation update. Discard them only when replacing a model.
		if ( _configuredModel is not null )
		{
			foreach ( var anchor in _effectAnchors.Values ) anchor.Destroy();
			_effectAnchors.Clear();
			_muzzleFlashes.Clear();
			_worldParticles.Clear();
		}
		_configuredModel = model;
		if ( WeaponBodyGroup is { } group ) Renderer.SetBodyGroup( "weapons", group );
		_weapon = GetComponentInParent<BaseCombatWeapon>();
		if ( _weapon is BulletWeapon gun ) gun.ApplySilencerBodyGroup( Renderer, gun.Silenced );
		_attachmentsResolved = false;
		// Flashes, tracers and shells are rebuilt from HL2's code; see WeaponEffects.
		MuzzleEffect = null;
		EjectBrass = null;
		TracerEffect = null;
		_mount = MountContent.Of( model );
		_sourceMount = Sandbox.Mounting.Directory.Get( _mount ) as SourceGameMount;
		var lookup = ModelSequences.Of( model );
		var sequences = lookup.All;
		var clips = model.AnimationClips();
		SourceModelSequenceData[] Activities( string activity ) =>
			lookup.WithActivity( activity ).Where( s => !s.Delta && clips.ContainsKey( s.Name ) ).ToArray();
		_hitSwings = _weapon is MeleeWeapon ? Activities( "ACT_VM_HITCENTER" ) : [];
		_missSwings = _weapon is MeleeWeapon ? Activities( "ACT_VM_MISSCENTER" ) : [];
		_flashType = WeaponEffects.FlashType( sequences );
		_plainClips = WeaponClips.Resolve( model, this );
		if ( _weapon is ProjectileWeapon projectile && _plainClips.Throws )
			_plainClips = projectile.ConfigureThrow( model, _plainClips );
		_primaryAttacks = Activities( "ACT_VM_PRIMARYATTACK" );
		if ( _missSwings.Length > 0 && _hitSwings.Length == 0 )
			_hitSwings = [.. _primaryAttacks, .. Activities( "ACT_VM_SECONDARYATTACK" )];
		_burstAttacks = _plainClips.Burst is null ? [] : Activities( "ACT_VM_SECONDARYATTACK" );
		_silencedClips = _plainClips.AttachSilencer is null ? null : WeaponClips.Resolve( model, this, "_SILENCED" );
		_silencedAttacks = _silencedClips is null ? [] : Activities( "ACT_VM_PRIMARYATTACK_SILENCED" );
		_clips = _plainClips;
		var suffix = (_weapon as Weapon)?.DeployedActivitySuffix ?? "_DEPLOYED";
		_deployedFire = lookup.FindActivity( "ACT_VM_PRIMARYATTACK" + suffix );
		_deployClip = lookup.FindActivity( (_weapon as Weapon)?.DeployActivity ?? "ACT_VM_DEPLOY" );
		_undeployClip = lookup.FindActivity( (_weapon as Weapon)?.UndeployActivity ?? "ACT_VM_UNDEPLOY" );
		_deployedClips = lookup.FindActivity( "ACT_VM_IDLE" + suffix ) is null ? null : WeaponClips.Resolve( model, this, suffix );
		SelectClips();
		if ( _pending == Draw ) _pending = DrawClip;
		IsIncremental = _clips.Incremental;
		_choices = [.. InteractionClips( lookup ), .. Choices( _plainClips ), .. _silencedClips is null ? [] : Choices( _silencedClips ),
			.. _deployedClips is null ? [] : Choices( _deployedClips ), (_deployClip, false), (_undeployClip, false), (_deployedFire, false),
			.. _hitSwings.Concat( _missSwings ).Concat( _primaryAttacks ).Concat( _burstAttacks ).Concat( _silencedAttacks ).Select( s => (s.Name, false) )];
		if ( AdditionalActivityPrefix is { Length: > 0 } prefix )
			_choices = [.. _choices, .. sequences.Where( s => !s.Delta && s.Activity?.StartsWith( prefix, StringComparison.Ordinal ) == true )
				.Select( s => (s.Name, s.Looping) )];
		// Swings are picked by activity at attack time, so every clip under the prefix has to be playable.
		if ( ActivityPrefix is { Length: > 0 } own )
		{
			var star = own.IndexOf( '*' );
			var (head, tail) = star >= 0 ? (own[..star], own[(star + 1)..]) : (own, "");
			_choices = [.. _choices, .. sequences.Where( s => !s.Delta && s.Activity is { } act && act.StartsWith( head, StringComparison.Ordinal )
				&& act.EndsWith( tail, StringComparison.Ordinal ) && act.Length > head.Length + tail.Length ).Select( s => (s.Name, s.Looping) )];
		}
		if ( _weapon is Weapon mounted ) _choices = [.. mounted.AdditionalViewSequences, (mounted.HolsterSequence, false), .. _choices];
		_muzzleEventClips.Clear();
		foreach ( var sequence in sequences )
			if ( sequence.Events.Any( AnimEvents.IsMuzzleFlash ) ) _muzzleEventClips.Add( sequence.Name );
		_hasVentPose = model.GetData<SourceModelPoseLayerData[]>()?.Any( p => p.Parameter == "VentPoses" ) == true;
		_crouched.Clear();
		_crouchedBase.Clear();
		foreach ( var (name, _) in _choices )
			if ( lookup.Get( name ) is { Activity.Length: > 0 } sequence
				&& lookup.FindActivity( sequence.Activity, Crouch, sequence.Delta ) is { } variant && variant != name
				&& lookup.Get( variant ).ActivityModifiers.Contains( "crouch", StringComparer.OrdinalIgnoreCase ) )
			{
				_crouched[name] = variant;
				_crouchedBase.TryAdd( variant, name );
			}
		_sprintClip = lookup.FindActivity( "ACT_VM_SPRINT" );
		_sprintRaise = lookup.FindActivity( "ACT_VM_RAISE_FROM_SPRINT" );
		_choices = [.. _choices, .. _crouched.Values.Distinct().Select( name => (name, lookup.Get( name )?.Looping == true) ), (_sprintClip, true), (_sprintRaise, false)];
		_choices = _choices.Where( choice => !string.IsNullOrWhiteSpace( choice.Name ) ).DistinctBy( choice => choice.Name, StringComparer.OrdinalIgnoreCase ).ToArray();
		_animation?.Dispose();
		_animation = CreatePlayer( lookup, _clips.Idle );
		foreach ( var (name, _) in _choices )
			if ( lookup.Get( name ) is { Delta: true } shot && (UsesAdditiveActions && name != _clips.Idle || name == _clips.LastShot || name == _clips.LastShotLeft || name == _clips.SingleRoundIdle) )
				_animation.ActionLayers[name] = [shot];
			else if ( ActionVariants( lookup, clips, name ) is { Length: > 0 } variants )
				_animation.ActionLayers[name] = variants;
		_animation.ActionBase = _clips.Idle;
		_animation.EventFired += OnSequenceEvent;
		Renderer.RenderOptions.Overlay = true;
		UpdateHands();
	}

	static (string Name, bool Loop)[] Choices( WeaponClips clips ) => [(clips.Idle, true), (clips.LoweredIdle, true), (clips.Lower, false), (clips.Raise, false), (clips.EmptyIdle, true), (clips.Draw, false), (clips.EmptyDraw, false), (clips.Fire, false),
		(clips.SecondaryFire, false), (clips.DryFire, false), (clips.LastShot, false), (clips.LastShotLeft, false), (clips.SingleRoundIdle, true), (clips.Reload, false), (clips.EmptyReload, false), (clips.ReloadInsert, false),
		(clips.ReloadEnd, false), (clips.Pump, false), (clips.Bolt, false), (clips.ThrowWindup, false), (clips.LowWindup, false), (clips.Lob.Clip, false), (clips.SecondaryWindup, false),
		(clips.EmptyTube.Start, false), (clips.EmptyTube.Insert, false), (clips.EmptyTube.End, false), (clips.EmptyTubeReady, false),
		(clips.AttachSilencer, false), (clips.DetachSilencer, false), .. clips.BeltIdle.Select( name => (name, true) ), .. clips.BeltFire.Select( name => (name, false) ), .. clips.Recoil.Select( name => (name, false) )];

	/// <summary>Silenced weapons play their *_SILENCED clips.</summary>
	void SelectClips() => _clips = _weapon switch
	{
		Weapon { UsesDeployedClips: true } => _deployedClips ?? _plainClips,
		BulletWeapon { Silenced: true } => _silencedClips ?? _plainClips,
		_ => _plainClips
	};

	internal void OnDeployChanged( bool deployed )
	{
		if ( _deployedClips is null ) return;
		_clips = deployed ? _deployedClips : _plainClips;
		ResetBurst();
		Play( (deployed ? _deployClip : _undeployClip) ?? IdleClip );
	}
}
