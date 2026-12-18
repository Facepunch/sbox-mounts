using Sandbox.Animation;

namespace Source1.L4d2;

public sealed class ReloadSoundEvent : AnimationEvent
{
	public string SoundName { get; set; }

	internal static void Bake( ClipBuilder builder, SourceModelSequenceData sequence )
	{
		foreach ( var ev in sequence.Events )
			if ( Sounds.IsSoundEvent( ev ) && !string.IsNullOrWhiteSpace( ev.Options ) )
				builder.AddEvent( ev.Cycle, new ReloadSoundEvent { SoundName = ev.Options } );
	}
}

[Hide]
public sealed class ReloadSounds : Component, Component.IAnimationEvent
{
	Weapon Weapon { get; set; }

	internal static void Listen( SkinnedModelRenderer body, Weapon weapon )
	{
		if ( !Application.IsDedicatedServer && weapon.WeaponModel is not SourceViewModel && weapon.HoldGraph is not null )
			body.GetOrAddComponent<ReloadSounds>().Weapon = weapon;
	}

	protected override void OnAwake() => Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent ev )
	{
		if ( ev is not ReloadSoundEvent cue || !Weapon.IsValid() || !Weapon.IsActive || Weapon.WeaponModel is SourceViewModel ) return;
		if ( Sounds.Sound( cue.SoundName, "l4d2" ) is { } sound )
			Sounds.PlayWeaponSound( Weapon, sound );
	}
}
