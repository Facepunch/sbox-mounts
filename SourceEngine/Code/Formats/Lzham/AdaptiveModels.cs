// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal sealed class AdaptiveBitModel
{
	private const int ProbBits = 11;
	private const int ProbScale = 1 << ProbBits;
	private const int ProbMoveBits = 5;

	public AdaptiveBitModel()
	{
		Clear();
	}

	public AdaptiveBitModel( AdaptiveBitModel other )
	{
		_probability0 = other._probability0;
	}

	public void Clear()
	{
		_probability0 = (ushort)(ProbScale >> 1);
	}

	public void SetProbability0( float probability )
	{
		var scaled = (uint)(probability * ProbScale);
		_probability0 = (ushort)LzhamMath.Clamp( scaled, 1u, (uint)(ProbScale - 1) );
	}

	public ushort Probability0 => _probability0;

	public void Update( uint bit )
	{
		if ( bit == 0 )
		{
			_probability0 += (ushort)( (ProbScale - _probability0) >> ProbMoveBits );
		}
		else
		{
			_probability0 -= (ushort)( _probability0 >> ProbMoveBits );
		}
	}

	private ushort _probability0;
}

internal sealed class QuasiAdaptiveHuffmanModel
{
	private ushort[] _frequencies = Array.Empty<ushort>();
	private ushort[] _initialFrequencies;
	private byte[] _codeSizes = Array.Empty<byte>();
	private readonly PrefixCoding.DecoderTables _tables = new();

	private int _totalSymbols;
	private int _maxCycle;
	private int _updateCycle;
	private int _symbolsUntilUpdate;
	private int _totalCount;
	private int _decoderTableBits;
	private bool _fastUpdating;
	private bool _usePolarCodes;

	public int TotalSymbols => _totalSymbols;
	public int SymbolsUntilUpdate => _symbolsUntilUpdate;
	public PrefixCoding.DecoderTables Tables => _tables;
	public ReadOnlySpan<byte> CodeSizes => _codeSizes;
	public ReadOnlySpan<ushort> Frequencies => _frequencies;
	public int DecoderTableBits => _decoderTableBits;

	public void CopyFrom( QuasiAdaptiveHuffmanModel other )
	{
		_totalSymbols = other._totalSymbols;
		_maxCycle = other._maxCycle;
		_updateCycle = other._updateCycle;
		_symbolsUntilUpdate = other._symbolsUntilUpdate;
		_totalCount = other._totalCount;
		_decoderTableBits = other._decoderTableBits;
		_fastUpdating = other._fastUpdating;
		_usePolarCodes = other._usePolarCodes;

		if ( _frequencies.Length != other._frequencies.Length )
			_frequencies = new ushort[other._frequencies.Length];
		if ( _codeSizes.Length != other._codeSizes.Length )
			_codeSizes = new byte[other._codeSizes.Length];

		other._frequencies.AsSpan().CopyTo( _frequencies );
		other._codeSizes.AsSpan().CopyTo( _codeSizes );

		_tables.CopyFrom( other._tables );

		if ( other._initialFrequencies != null )
			_initialFrequencies = other._initialFrequencies.ToArray();
		else
			_initialFrequencies = null;
	}

	public bool Initialize( bool encoding, int totalSymbols, bool fastUpdating, bool usePolarCodes, ReadOnlySpan<ushort> initialFrequencies = default )
	{
		if ( encoding )
			throw new NotSupportedException( "Encoding is not supported in the managed port." );

		_totalSymbols = totalSymbols;
		_fastUpdating = fastUpdating;
		_usePolarCodes = usePolarCodes;
		_symbolsUntilUpdate = 0;

		if ( _frequencies.Length != totalSymbols )
			_frequencies = new ushort[totalSymbols];
		if ( _codeSizes.Length != totalSymbols )
			_codeSizes = new byte[totalSymbols];

		if ( !initialFrequencies.IsEmpty )
		{
			_initialFrequencies = initialFrequencies.ToArray();
		}
		else
		{
			_initialFrequencies = null;
		}

		_decoderTableBits = totalSymbols <= 16
			? 0
			: Math.Min( 1 + (int)LzhamMath.CeilLog2( (uint)totalSymbols ), PrefixCoding.MaxTableBits );

		if ( fastUpdating )
		{
			_maxCycle = (Math.Max( 64, totalSymbols ) + 6) << 5;
		}
		else
		{
			_maxCycle = (Math.Max( 24, totalSymbols ) + 6) * 12;
		}

		_maxCycle = Math.Min( _maxCycle, 32767 );

		return Reset();
	}

	public bool Reset()
	{
		if ( _totalSymbols == 0 )
			return true;

		if ( _initialFrequencies != null && _initialFrequencies.Length == _totalSymbols )
		{
			_updateCycle = 0;
			for ( int i = 0; i < _totalSymbols; i++ )
			{
				ushort freq = _initialFrequencies[i];
				_frequencies[i] = freq;
				_updateCycle += freq;
			}
		}
		else
		{
			for ( int i = 0; i < _totalSymbols; i++ )
				_frequencies[i] = 1;
			_updateCycle = _totalSymbols;
		}

		_totalCount = 0;
		_symbolsUntilUpdate = 0;

		if ( !UpdateTablesInternal() )
			return false;

		_symbolsUntilUpdate = _updateCycle = 8;
		return true;
	}

	public void ResetUpdateRate()
	{
		_totalCount += _updateCycle - _symbolsUntilUpdate;

		if ( _totalCount > _totalSymbols )
			Rescale();

		_symbolsUntilUpdate = _updateCycle = Math.Min( 8, _updateCycle );
	}

	public void OnSymbolDecoded( int symbol )
	{
		uint freq = (uint)_frequencies[symbol] + 1;
		_frequencies[symbol] = (ushort)freq;

		if ( --_symbolsUntilUpdate == 0 )
		{
			if ( !UpdateTablesInternal() )
				throw new InvalidOperationException( "Failed to refresh LZHAM Huffman tables." );
		}
	}

	private void Rescale()
	{
		uint total = 0;
		for ( int i = 0; i < _totalSymbols; i++ )
		{
			uint freq = (uint)(_frequencies[i] + 1) >> 1;
			total += freq;
			_frequencies[i] = (ushort)freq;
		}

		_totalCount = (int)total;
	}

	private bool UpdateTablesInternal()
	{
		if ( _totalSymbols == 0 )
			return true;

		_totalCount += _updateCycle;

		while ( _totalCount >= 32768 )
			Rescale();

		bool status;
		uint maxCodeSize;
		uint totalFreq;

		var freqSpan = _frequencies.AsSpan( 0, _totalSymbols );
		var codeSizeSpan = _codeSizes.AsSpan( 0, _totalSymbols );

		if ( _usePolarCodes )
			status = PolarCodes.Generate( freqSpan, codeSizeSpan, out maxCodeSize, out totalFreq );
		else
			status = HuffmanCodes.Generate( freqSpan, codeSizeSpan, out maxCodeSize, out totalFreq );

		if ( !status || totalFreq != (uint)_totalCount )
			return false;

		if ( maxCodeSize > PrefixCoding.MaxExpectedCodeSize )
		{
			status = PrefixCoding.LimitMaxCodeSize( _totalSymbols, codeSizeSpan, PrefixCoding.MaxExpectedCodeSize );
			if ( !status )
				return false;
		}

		status = PrefixCoding.GenerateDecoderTables( _totalSymbols, codeSizeSpan, _tables, _decoderTableBits );
		if ( !status )
			return false;

		_updateCycle = _fastUpdating ? (_updateCycle << 1) : (5 * _updateCycle) >> 2;
		if ( _updateCycle > _maxCycle )
			_updateCycle = _maxCycle;

		if ( _updateCycle < 1 )
			_updateCycle = 1;

		_symbolsUntilUpdate = _updateCycle;

		return true;
	}
}
