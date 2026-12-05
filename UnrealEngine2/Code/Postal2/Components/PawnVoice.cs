using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2;

internal static class PawnVoice
{
	internal static SoundHandle Speak( BaseNpc npc, SoundFile file, GameObject mouth = null )
	{
		if ( mouth.IsValid() ) return npc.Renderer.SpeakSound( file, mouth: mouth );

		var voice = npc.Renderer.SpeakSound( file, mouth: npc.GameObject );
		if ( voice.IsValid() )
		{
			voice.Position = npc.EyePosition;
			voice.LocalTransform = new Transform( npc.WorldTransform.PointToLocal( voice.Position ) );
		}
		return voice;
	}
}
