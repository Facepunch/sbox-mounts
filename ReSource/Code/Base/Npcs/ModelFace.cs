using System;

namespace Respawn;

/// <summary>Maps the phonemes of the playing wave through the actor's own facial controls and flex rules.</summary>
internal sealed partial class ModelFace
{
	readonly SkinnedModelRenderer _renderer;
	readonly Model _model;
	readonly ModelFlexRules _rules;
	readonly RespawnGameMount _mount;
	readonly FlexSettings _normal, _weak, _strong;
	readonly Dictionary<string, int> _indices = new( StringComparer.OrdinalIgnoreCase );
	readonly float[] _controls, _weights, _delayedWeights, _previous;
	readonly (ModelFlexRules.Shape Shape, bool Delayed)[] _shapes;
	bool _settling;
	bool _neutral;

	// The engine audio analyzer's visemes, in order, mapped to Faceposer phoneme names.
	internal static readonly string[] VisemePhonemes = ["<sil>", "p", "f", "th", "d", "g", "ch", "s", "n", "r", "aa", "eh", "ih", "ow", "uw"];
	readonly FlexSettings.Weight[][] _visemePoses;
	internal bool HasVisemePoses { get; }

	internal ModelFace( SkinnedModelRenderer renderer, ModelFlexRules rules, RespawnGameMount mount, string phonemeFile )
	{
		_renderer = renderer;
		_model = renderer.Model;
		_rules = rules;
		_mount = mount;
		_normal = mount.ExpressionFile( phonemeFile );
		_weak = mount.ExpressionFile( phonemeFile + "_weak" );
		_strong = mount.ExpressionFile( phonemeFile + "_strong" );
		if ( _normal is not null ) _visemePoses = VisemePhonemes.Select( p => _normal.ByName.GetValueOrDefault( p ) ).ToArray();
		for ( int i = 0; i < rules.Controllers.Length; i++ ) _indices[rules.Controllers[i].Name] = i;
		_controls = new float[rules.Controllers.Length];
		_weights = new float[rules.Descriptors.Length];
		var names = renderer.Morphs.Names.ToHashSet( StringComparer.OrdinalIgnoreCase );
		_delayedWeights = new float[_weights.Length];
		_shapes = rules.Shapes.SelectMany( shape => new[] { (Shape: shape, Delayed: false),
			(Shape: shape with { Name = ModelFlexRules.DelayedName( shape.Name ) }, Delayed: true) } )
			.Where( item => names.Contains( item.Shape.Name ) ).ToArray();
		_previous = new float[_shapes.Length];
		HasVisemePoses = _shapes.Length > 0 && _visemePoses?.Any( pose => pose?.Any( w => _indices.ContainsKey( w.Controller ) && w.Value != 0 ) == true ) == true;
	}

	internal void Update( WaveSentence sentence, float time, float blink, FaceScene scene, float sceneAge, Vector3? lookTarget, FaceScene speechScene, float speechAge, IReadOnlyList<float> visemes )
	{
		var neutral = sentence is null && blink == 0 && scene is null && speechScene is null && visemes is null;
		if ( neutral && _neutral && !_settling )
		{
			if ( UpdateEyes( lookTarget ) ) Apply();
			return;
		}
		_neutral = neutral;
		Array.Clear( _controls );
		if ( scene is not null ) ApplyScene( scene, scene.PlaybackTime( sceneAge ) );
		if ( speechScene is not null ) ApplyScene( speechScene, speechAge );
		if ( blink > 0 && _indices.TryGetValue( "blink", out var iBlink ) ) _controls[iBlink] = MathF.Min( 1, _controls[iBlink] + blink );
		if ( sentence is not null && speechScene?.IgnorePhonemes != true ) AddSpeech( sentence, time );
		else if ( visemes is not null )
			for ( int i = 1; i < Math.Min( visemes.Count, _visemePoses.Length ); i++ )
				if ( visemes[i] > 0 && _visemePoses[i] is { } pose ) Add( pose, visemes[i] );
		UpdateEyes( lookTarget );
		Apply();
	}

	void ApplyScene( FaceScene scene, float time )
	{
		var sceneInfluence = scene.Ramp.Length == 0 ? 1 : FaceScene.Sample( scene.Ramp, time, scene.Duration, 0 );
		foreach ( var e in scene.Events )
		{
			if ( time < e.Start || time > e.End || e.Type is not (2 or 10) ) continue;
			float elapsed = time - e.Start, duration = e.End - e.Start;
			float influence = e.Ramp.Length == 0 ? sceneInfluence : sceneInfluence * FaceScene.Sample( e.Ramp, elapsed, duration, 0 );
			if ( e.Type == 2 && _mount.ExpressionFile( e.Parameter )?.ByName.GetValueOrDefault( e.Setting ) is { } pose )
			{
				foreach ( var weight in pose )
					SetControl( weight.Controller, weight.Value, Math.Clamp( influence * weight.Influence, 0, 1 ) );
			}
			foreach ( var track in e.Tracks )
			{
				float range = track.Max - track.Min;
				float value = FaceScene.Sample( track.Magnitude, elapsed, duration, range == 0 ? 0 : -track.Min / range );
				if ( range != 0 ) value = track.Min + range * value;
				if ( track.Balance is null ) SetControl( track.Controller, value, influence );
				else
				{
					float balance = FaceScene.Sample( track.Balance, elapsed, duration, 0.5f );
					SetControl( track.Right, value * MathF.Min( 1, 2 * (1 - balance) ), influence );
					SetControl( track.Left, value * MathF.Min( 1, 2 * balance ), influence );
				}
			}
		}
	}

	void SetControl( string name, float value, float influence )
	{
		if ( _indices.TryGetValue( name, out int index ) )
			_controls[index] += (value - _controls[index]) * influence;
	}

	void AddSpeech( WaveSentence sentence, float time )
	{
		var intensity = sentence.Intensity( time );
		var edge = Math.Clamp( intensity, 0.4f, 0.6f );
		var emphasis = intensity < edge ? _weak : _strong;
		var width = 0.08f;
		var tags = sentence.Phonemes;
		for ( int i = 0; i < tags.Length; i++ )
		{
			var tag = tags[i];
			if ( time > tag.Start && time < tag.End )
			{
				var until = i + 1 < tags.Length ? (tags[i + 1].Start == tag.End ? tags[i + 1].End : tags[i + 1].Start) - time : tag.End - tag.Start;
				width = MathF.Max( width, MathF.Min( until, tag.End - tag.Start ) );
			}
			float overlap = MathF.Min( tag.End, time + width ) - MathF.Max( tag.Start, time );
			if ( overlap <= 0 || _normal?.ByIndex.GetValueOrDefault( tag.Code ) is not { } normal ) continue;
			var scale = overlap / width;
			var other = emphasis?.ByIndex.GetValueOrDefault( tag.Code );
			var blend = other is null ? 0 : MathF.Abs( intensity - edge ) / 0.4f;
			Add( normal, 2 * edge * (1 - blend) * scale );
			if ( blend > 0 ) Add( other, blend * scale );
		}
	}

	void Apply()
	{
		_rules.Evaluate( _controls, _weights );
		var decay = MathF.Pow( 0.8f, Time.Delta / 0.033f );
		_settling = false;
		for ( int i = 0; i < _weights.Length; i++ )
		{
			float difference = (_delayedWeights[i] - _weights[i]) * decay;
			if ( MathF.Abs( difference ) < 0.00001f ) difference = 0;
			_delayedWeights[i] = _weights[i] + difference;
			_settling |= difference != 0;
		}
		_rules.ApplyEyelids( _weights, _lidAxes );
		for ( int i = 0; i < _shapes.Length; i++ )
		{
			var (shape, delayed) = _shapes[i];
			var value = shape.Weight( (delayed ? _delayedWeights : _weights)[shape.Descriptor] );
			if ( value == _previous[i] ) continue;
			_renderer.Morphs.Set( shape.Name, value, 0 );
			_previous[i] = value;
		}
	}

	void Add( FlexSettings.Weight[] pose, float amount )
	{
		foreach ( var weight in pose )
			if ( _indices.TryGetValue( weight.Controller, out int i ) ) _controls[i] += amount * weight.Value;
	}

	internal void Clear()
	{
		if ( _renderer.IsValid() && _renderer.Model == _model )
			for ( int i = 0; i < _shapes.Length; i++ )
				if ( _renderer.Morphs.ContainsOverride( _shapes[i].Shape.Name ) ) _renderer.Morphs.Clear( _shapes[i].Shape.Name, 0 );
		ClearEyes();
		_neutral = false;
		Array.Clear( _previous );
		Array.Clear( _delayedWeights );
	}
}
