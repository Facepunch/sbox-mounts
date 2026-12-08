using System;

namespace Source1;

[Sandbox.ModelEditor.GameData( "morph_frames" ), Hide]
internal sealed class SpeechMorphFrames : Dictionary<string, Dictionary<string, float>>
{
	internal static SpeechMorphFrames Build( ModelFlexRules rules, FlexSettings phonemes )
	{
		var frames = new SpeechMorphFrames();
		var controls = new float[rules.Controllers.Length];
		var neutral = new float[rules.Descriptors.Length];
		var weights = new float[neutral.Length];
		rules.Evaluate( controls, neutral );
		for ( int i = 1; i < ModelFace.VisemePhonemes.Length; i++ )
		{
			if ( !phonemes.ByName.TryGetValue( ModelFace.VisemePhonemes[i], out var pose ) ) continue;
			Array.Clear( controls );
			foreach ( var weight in pose )
			{
				int index = Array.FindIndex( rules.Controllers, c => string.Equals( c.Name, weight.Controller, StringComparison.OrdinalIgnoreCase ) );
				if ( index >= 0 ) controls[index] += weight.Value;
			}
			rules.Evaluate( controls, weights );
			var frame = new Dictionary<string, float>();
			foreach ( var shape in rules.Shapes )
			{
				float delta = shape.Weight( weights[shape.Descriptor] ) - shape.Weight( neutral[shape.Descriptor] );
				if ( delta <= 0 ) continue;
				frame[shape.Name] = delta;
				frame[ModelFlexRules.DelayedName( shape.Name )] = delta;
			}
			if ( frame.Count > 0 ) frames[Visemes.MorphNames[i]] = frame;
		}
		return frames;
	}
}
