using System.Buffers.Binary;
using System.Security.Cryptography;

namespace SudoSys.Api.Backup;

/// <summary>
/// Cifra em blocos (PROP-008 §3): PBKDF2-SHA256 deriva uma chave por arquivo e cada bloco é um AES-256-GCM.
/// O nonce é o contador do bloco mais a marca de último (a construção STREAM, como no formato age), então
/// bloco trocado, repetido, removido ou arquivo cortado não autentica. O cabeçalho entra como dado autenticado.
/// </summary>
public static class BackupCipher
{
    public const int ChunkSize = 64 * 1024;
    public const int TagSize = 16;
    public const int HeaderSize = 8 + 1 + 4 + SaltSize;
    public const int Iterations = 600_000;
    public const int MinPasswordLength = 12;

    private const int SaltSize = 16;
    private const byte FormatVersion = 1;
    private const int MaxIterations = 10_000_000;

    private static ReadOnlySpan<byte> Magic => "SUDOBKP\0"u8;

    public sealed class Writer : IDisposable
    {
        private readonly Stream _output;
        private readonly AesGcm _aes;
        private readonly byte[] _header;
        private readonly byte[] _plain = new byte[ChunkSize];
        private readonly byte[] _cipher = new byte[ChunkSize + TagSize];
        private int _buffered;
        private long _counter;

        private Writer(Stream output, AesGcm aes, byte[] header)
        {
            _output = output;
            _aes = aes;
            _header = header;
        }

        public static async Task<Writer> CreateAsync(Stream output, string password, CancellationToken token = default)
        {
            if (password.Length < MinPasswordLength)
            {
                throw new BackupException($"A senha do backup precisa de pelo menos {MinPasswordLength} caracteres.");
            }

            var header = new byte[HeaderSize];
            Magic.CopyTo(header);
            header[8] = FormatVersion;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(9), Iterations);
            RandomNumberGenerator.Fill(header.AsSpan(13));
            await output.WriteAsync(header, token);
            return new Writer(output, CreateAes(password, header), header);
        }

        public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken token = default)
        {
            while (data.Length > 0)
            {
                // Só sai um bloco cheio quando há mais dados: o último precisa da marca.
                if (_buffered == ChunkSize)
                {
                    await FlushAsync(last: false, token);
                }

                var take = Math.Min(data.Length, ChunkSize - _buffered);
                data.Span[..take].CopyTo(_plain.AsSpan(_buffered));
                _buffered += take;
                data = data[take..];
            }
        }

        public Task CompleteAsync(CancellationToken token = default) => FlushAsync(last: true, token);

        public void Dispose()
        {
            CryptographicOperations.ZeroMemory(_plain);
            _aes.Dispose();
        }

        private async Task FlushAsync(bool last, CancellationToken token)
        {
            _aes.Encrypt(
                Nonce(_counter++, last), _plain.AsSpan(0, _buffered), _cipher.AsSpan(0, _buffered),
                _cipher.AsSpan(_buffered, TagSize), _header);
            await _output.WriteAsync(_cipher.AsMemory(0, _buffered + TagSize), token);
            _buffered = 0;
        }
    }

    /// <summary>Entrega cada bloco já autenticado; nada sem autenticação sai daqui.</summary>
    public static async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadAsync(
        Stream input, string password,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        var header = new byte[HeaderSize];
        if (await input.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, token) < HeaderSize
            || !header.AsSpan(0, 8).SequenceEqual(Magic))
        {
            throw new BackupException("O arquivo não é um backup do SUDO SYS.");
        }

        if (header[8] != FormatVersion)
        {
            throw new BackupException($"Formato de backup {header[8]} desconhecido por esta versão.");
        }

        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(9));
        if (iterations is < 1 or > MaxIterations)
        {
            throw Damaged();
        }

        using var aes = CreateAes(password, header);
        const int Frame = ChunkSize + TagSize;
        // Um byte além do bloco diz se ele é o último.
        var cipher = new byte[Frame + 1];
        var plain = new byte[ChunkSize];
        var buffered = 0;
        var last = false;
        for (long counter = 0; !last; counter++)
        {
            buffered += await input.ReadAtLeastAsync(
                cipher.AsMemory(buffered), cipher.Length - buffered, throwOnEndOfStream: false, token);
            last = buffered <= Frame;
            var length = Math.Min(buffered, Frame) - TagSize;
            if (length < 0)
            {
                throw Damaged();
            }

            try
            {
                aes.Decrypt(
                    Nonce(counter, last), cipher.AsSpan(0, length), cipher.AsSpan(length, TagSize),
                    plain.AsSpan(0, length), header);
            }
            catch (AuthenticationTagMismatchException)
            {
                throw Damaged();
            }

            yield return plain.AsMemory(0, length);
            if (!last)
            {
                cipher[0] = cipher[Frame];
                buffered = 1;
            }
        }
    }

    private static BackupException Damaged() =>
        new("Senha do backup incorreta ou arquivo corrompido.");

    private static AesGcm CreateAes(string password, byte[] header)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(
            password, header.AsSpan(13), BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(9)),
            HashAlgorithmName.SHA256, 32);
        try
        {
            return new AesGcm(key, TagSize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] Nonce(long counter, bool last)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(3), counter);
        nonce[11] = last ? (byte)1 : (byte)0;
        return nonce;
    }
}
