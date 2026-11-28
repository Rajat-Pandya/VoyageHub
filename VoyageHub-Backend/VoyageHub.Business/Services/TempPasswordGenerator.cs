using System;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace VoyageHub.Business.Services;

public interface ITempPasswordGenerator
{
    string Generate();
    string HashPassword(string password);
    DateTime GetExpiryUtc();
}

public class TempPasswordGenerator : ITempPasswordGenerator
{
    private const int DefaultLength = 14;
    private const int DefaultExpiryHours = 72;
    private const int BcryptWorkFactor = 11;

    private static readonly char[] UpperChars = "ABCDEFGHJKLMNPQRSTUVWXYZ".ToCharArray();
    private static readonly char[] LowerChars = "abcdefghijkmnpqrstuvwxyz".ToCharArray();
    private static readonly char[] DigitChars = "23456789".ToCharArray();
    private static readonly char[] SymbolChars = "!@#$%^&*-_=+?".ToCharArray();
    private static readonly char[] AllChars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%^&*-_=+?".ToCharArray();

    private readonly int _expiryHours;

    public TempPasswordGenerator(IConfiguration configuration)
    {
        var raw = configuration["Auth:TempPasswordHours"];
        _expiryHours = int.TryParse(raw, out var hrs) && hrs > 0 ? hrs : DefaultExpiryHours;
    }

    public string Generate()
    {
        var buffer = new char[DefaultLength];
        buffer[0] = Pick(UpperChars);
        buffer[1] = Pick(LowerChars);
        buffer[2] = Pick(DigitChars);
        buffer[3] = Pick(SymbolChars);

        for (int i = 4; i < DefaultLength; i++)
        {
            buffer[i] = Pick(AllChars);
        }

        for (int i = DefaultLength - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
        }

        return new string(buffer);
    }

    public string HashPassword(string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password, BcryptWorkFactor);
    }

    public DateTime GetExpiryUtc()
    {
        return DateTime.UtcNow.AddHours(_expiryHours);
    }

    private static char Pick(char[] pool)
    {
        return pool[RandomNumberGenerator.GetInt32(pool.Length)];
    }
}
