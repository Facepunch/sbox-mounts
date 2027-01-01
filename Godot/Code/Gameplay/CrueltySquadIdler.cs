using System;

namespace CrueltySquad;

/// <summary>Anim_Autoplay.gd: plays one animation round and round.</summary>
public sealed partial class CrueltySquadIdler : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public string Animation { get; set; }

	bool _playing;

	protected override void OnUpdate()
	{
		CrueltySquadProbeLighting.Update( Scene );
		if ( _playing || !Renderer.IsValid() || string.IsNullOrEmpty( Animation ) )
			return;

		try
		{
			if ( Renderer.Sequence is not { } sequence )
				return;
			sequence.Name = Animation;
			sequence.Looping = true;
			_playing = true;
		}
		catch ( NullReferenceException )
		{
			// Not ready to animate yet.
		}
	}
}
