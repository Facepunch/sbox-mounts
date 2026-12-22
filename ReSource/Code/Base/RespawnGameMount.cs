using System;
using System.Collections.Concurrent;
using System.IO;
using Sandbox.Animation;

namespace Respawn;

/// <summary>
/// Standalone base mount for Respawn Entertainment games (Apex Legends / RTech RPak + StarPak + rBSP + Miles).
/// Completely decoupled from SourceEngine so Respawn ships in its own mount assembly.
/// </summary>
public abstract class RespawnGameMount : BaseGameMount
{
	protected virtual string ContentDirectory => ".";
	public virtual long AppId => 0;
	public override long? SteamAppId => AppId > 0 ? AppId : null;
	public virtual GameRules GameRules { get; } = new();
	private protected virtual bool IsRespawn => true;
	internal virtual float ViewModelFov => ViewModel.DefaultFieldOfView;
	protected internal virtual ViewModelMotion.Settings ViewModelMovement => ViewModelMotion.Settings.Default;
	protected internal virtual bool ResetFireOnHolsteredReload => false;
	protected internal virtual bool UseDrawSequenceDuration => false;
	protected internal virtual bool KeepAttackCooldown( BaseCombatWeapon weapon ) => false;

	internal delegate GraphBuilder.Node PoseAdjustment( string sequence, GraphBuilder.Node pose );
	internal virtual PoseAdjustment CreatePoseAdjustment( Model model, IEnumerable<string> names, GraphBuilder builder, Func<SourceModelSequenceData.BlendAxis, GraphBuilder.Node> parameter ) => null;

	private readonly ConcurrentDictionary<string, SourceAnimations> _animations = new( StringComparer.OrdinalIgnoreCase );

	internal void RegisterAnimations( string relativeModelPath, SourceAnimations animations )
	{
		if ( !string.IsNullOrEmpty( relativeModelPath ) && animations is not null )
			_animations[relativeModelPath] = animations;
	}

	internal void AddAnimations( string model, SourceAnimations value ) => RegisterAnimations( model, value );

	internal SourceAnimations BuiltAnimations( string resourcePath ) =>
		!string.IsNullOrEmpty( resourcePath ) && _animations.TryGetValue( resourcePath, out var anims ) ? anims : null;

	internal SourceAnimations Animations( string model )
	{
		if ( string.IsNullOrEmpty( model ) ) return null;
		var path = model.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) ? model : $"mount://{Ident}/{model}";
		if ( _animations.TryGetValue( path, out var found ) )
			return found;

		// Building the model populates its animations.
		Model.Load( path );
		return _animations.TryGetValue( path, out found ) ? found : null;
	}

	internal virtual void ConfigureSequenceEvents( SourceModelSequenceData[] sequences ) { }
	internal virtual void PlayNpcEvent( Sandbox.Npcs.BaseNpc npc, SourceModelSequenceData sequence, SourceModelSequenceData.Event evt, AnimationPlayer player ) { }

	internal virtual ViewModel AddWeaponViewModel( GameObject root ) => root.AddComponent<ViewModel>();
	internal virtual bool DrawMuzzleFlash( string type, GameObject attachment, bool firstPerson, float scale ) => false;
	internal virtual ShellEjection ReadBrassEvent( SourceModelSequenceData.Event e ) => null;
	internal virtual string WeaponScriptClass( string name ) => name;
	internal virtual SourceModelWeaponData FindWeaponScript( string viewModel, string worldModel, string fallback, string weaponClass ) => null;
	internal virtual IReadOnlyList<SourceModelWeaponData> GetWeaponData( string modelPath ) => null;
	internal virtual string WeaponHoldName( string name, SourceModelWeaponData script ) => null;
	internal virtual Transform? WeaponHoldAnchor( Model model ) => null;
	internal virtual void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel ) { }

	protected internal virtual string[] VoicePatterns( string prefix, VoiceLine line ) => [];
	internal virtual bool IsFemaleActor( string model ) => false;
	internal virtual SoundMix SoundMix => null;
	internal virtual float SpeechDuration( string mountedWave ) => 0f;
	internal virtual FlexSettings ExpressionFile( string name ) => null;
	internal virtual FaceScene FacialScene( string path ) => null;

	internal virtual Surface GetSurface( string name, string fallback = null ) =>
		Surface.FindByName( name ) ?? (string.IsNullOrEmpty( fallback ) ? null : Surface.FindByName( fallback )) ?? Surface.FindByName( "default" );

	internal virtual bool TryOpenContentFile( string path, out Stream stream )
	{
		stream = null;
		return false;
	}

	internal virtual byte[] GetFileBytes( string path ) => null;
	internal virtual SoundEvent FindSoundEvent( string name ) => null;
	internal virtual string MapPickup( string name ) => null;
	internal virtual float SkillValue( string key, float fallback = 0f ) => fallback;
	internal virtual string[] SentenceSounds( string name ) => null;

	protected override void Shutdown()
	{
		_animations.Clear();
	}
}
