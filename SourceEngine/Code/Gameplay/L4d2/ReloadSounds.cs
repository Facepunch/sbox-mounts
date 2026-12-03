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
	internal MagazineFirearm Weapon { get; set; }
	protected override void OnAwake() => Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent ev )
	{
		if ( ev is not ReloadSoundEvent cue || !Weapon.IsValid() || !Weapon.IsActive || Weapon.WeaponModel is ViewModel ) return;
		if ( Sounds.Sound( cue.SoundName, "l4d2" ) is { } sound )
			Sounds.PlayWeaponSound( Weapon, sound );
	}
}
