using System.Diagnostics;
using StudentAttendanceSystem.Services;
using Xunit;

namespace StudentAttendanceSystem.Tests;

/// <summary>Unit tests of the PBKDF2 password hashing (no database).</summary>
public class PasswordHasherTests
{
    private readonly PasswordHasher _hasher = TestAuth.FastHasher();

    [Fact]
    public void Hash_has_the_documented_format_and_never_contains_the_password()
    {
        string password = TestAuth.NewPassword();
        string hash = _hasher.Hash(password);

        string[] parts = hash.Split('$');
        Assert.Equal(4, parts.Length);
        Assert.Equal("PBKDF2-SHA256", parts[0]);
        Assert.Equal(TestAuth.FastIterations.ToString(), parts[1]);
        Assert.Equal(PasswordHasher.SaltSize, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(PasswordHasher.HashSize, Convert.FromBase64String(parts[3]).Length);
        Assert.DoesNotContain(password, hash);
    }

    [Fact]
    public void Same_password_gives_different_hashes_because_of_the_random_salt()
    {
        string password = TestAuth.NewPassword();

        string first = _hasher.Hash(password);
        string second = _hasher.Hash(password);

        Assert.NotEqual(first, second);
        Assert.NotEqual(first.Split('$')[2], second.Split('$')[2]);
        Assert.Equal(PasswordVerification.Success, _hasher.Verify(password, first));
        Assert.Equal(PasswordVerification.Success, _hasher.Verify(password, second));
    }

    [Fact]
    public void Wrong_password_and_case_changes_do_not_verify()
    {
        string password = TestAuth.NewPassword();
        string hash = _hasher.Hash(password);

        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(password + "x", hash));
        Assert.Equal(PasswordVerification.Failed, _hasher.Verify(password.ToUpperInvariant(), hash));
        Assert.Equal(PasswordVerification.Failed, _hasher.Verify("", hash));
    }

    [Theory]
    [InlineData("Çok-gizli-şifreğüİı")]
    [InlineData("pass phrase with spaces inside")]
    [InlineData("😀 emoji 🔒 password ✓")]
    public void Unicode_passwords_round_trip(string password)
    {
        Assert.Equal(PasswordVerification.Success, _hasher.Verify(password, _hasher.Hash(password)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain-text-password")]
    [InlineData("PBKDF2-SHA256$1000$abc")]
    [InlineData("PBKDF2-SHA1$1000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("PBKDF2-SHA256$abc$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("PBKDF2-SHA256$-5$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("PBKDF2-SHA256$1000$not-base64!$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("PBKDF2-SHA256$1000$AAAA$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Malformed_or_foreign_hashes_never_verify_and_never_throw(string? stored)
    {
        Assert.Equal(PasswordVerification.Failed, _hasher.Verify("anything", stored));
    }

    [Fact]
    public void Too_few_iterations_are_refused_even_when_the_password_matches()
    {
        // A hash written with 1 iteration (e.g. by someone editing the database) must not be accepted.
        byte[] salt = new byte[PasswordHasher.SaltSize];
        byte[] hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(
            "the password"u8.ToArray(), salt, 1, System.Security.Cryptography.HashAlgorithmName.SHA256, PasswordHasher.HashSize);
        string weak = $"PBKDF2-SHA256$1${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";

        Assert.Equal(PasswordVerification.Failed, _hasher.Verify("the password", weak));
    }

    [Fact]
    public void Huge_iteration_counts_are_refused_without_spending_the_time()
    {
        string stored = _hasher.Hash("whatever").Replace($"${TestAuth.FastIterations}$", "$2000000000$");
        var watch = Stopwatch.StartNew();

        Assert.Equal(PasswordVerification.Failed, _hasher.Verify("whatever", stored));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Tampered_hash_or_salt_does_not_verify()
    {
        string password = TestAuth.NewPassword();
        string[] parts = _hasher.Hash(password).Split('$');
        byte[] hash = Convert.FromBase64String(parts[3]);
        hash[0] ^= 1;
        byte[] salt = Convert.FromBase64String(parts[2]);
        salt[0] ^= 1;

        Assert.Equal(PasswordVerification.Failed,
            _hasher.Verify(password, string.Join('$', parts[0], parts[1], parts[2], Convert.ToBase64String(hash))));
        Assert.Equal(PasswordVerification.Failed,
            _hasher.Verify(password, string.Join('$', parts[0], parts[1], Convert.ToBase64String(salt), parts[3])));
    }

    [Fact]
    public void Hash_with_fewer_iterations_than_current_asks_for_a_rehash()
    {
        string password = TestAuth.NewPassword();
        string old = new PasswordHasher(PasswordHasher.MinimumIterations).Hash(password);
        var stronger = new PasswordHasher(PasswordHasher.MinimumIterations * 2);

        Assert.Equal(PasswordVerification.SuccessRehashNeeded, stronger.Verify(password, old));
        Assert.Equal(PasswordVerification.Success, stronger.Verify(password, stronger.Hash(password)));
    }

    [Fact]
    public void Production_setting_follows_the_OWASP_recommendation()
    {
        var production = new PasswordHasher();
        Assert.Equal(600_000, production.Iterations);
        Assert.Equal(600_000, PasswordHasher.DefaultIterations);

        string password = TestAuth.NewPassword();
        string hash = production.Hash(password);
        Assert.StartsWith("PBKDF2-SHA256$600000$", hash);
        Assert.Equal(PasswordVerification.Success, production.Verify(password, hash));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(PasswordHasher.MaximumIterations + 1)]
    public void Unsafe_iteration_settings_are_rejected(int iterations)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PasswordHasher(iterations));
    }
}

/// <summary>Unit tests of the password rules and recovery codes.</summary>
public class PasswordPolicyTests
{
    [Fact]
    public void A_long_passphrase_is_accepted()
    {
        Assert.Empty(PasswordPolicy.Validate("blue river carries seven stones", "teacher.one"));
        Assert.Empty(PasswordPolicy.Validate(TestAuth.NewPassword()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Short1!")]
    [InlineData("elevenchars")]                 // 11 characters
    public void Short_passwords_are_refused(string password)
    {
        Assert.Contains(PasswordPolicy.Validate(password), e => e.Contains("at least 12"));
    }

    [Fact]
    public void Null_is_treated_as_empty()
    {
        Assert.NotEmpty(PasswordPolicy.Validate(null));
    }

    [Fact]
    public void Overlong_passwords_are_refused()
    {
        Assert.Contains(PasswordPolicy.Validate(new string('x', 60) + Guid.NewGuid().ToString("N") + new string('y', 60)),
            e => e.Contains("at most 128"));
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaa")]
    [InlineData("abababababababab")]
    public void Repeated_characters_are_refused(string password)
    {
        Assert.Contains(PasswordPolicy.Validate(password), e => e.Contains("different characters"));
    }

    [Theory]
    [InlineData("MyPassword-is-long")]
    [InlineData("zz-QWERTY-river-9")]
    [InlineData("river-123456-stone")]
    [InlineData("benim-şifrem-uzun")]
    [InlineData("attendance-river-9")]
    public void Passwords_built_from_common_parts_are_refused(string password)
    {
        Assert.Contains(PasswordPolicy.Validate(password), e => e.Contains("easy to guess"));
    }

    [Fact]
    public void Password_containing_the_user_name_is_refused_in_any_case()
    {
        Assert.Contains(PasswordPolicy.Validate("river-TEACHER.ONE-stone", "teacher.one"), e => e.Contains("user name"));
    }

    [Fact]
    public void Leading_or_trailing_spaces_are_refused()
    {
        Assert.Contains(PasswordPolicy.Validate(" blue river carries seven stones"), e => e.Contains("space"));
    }

    [Fact]
    public void Recovery_codes_are_random_grouped_and_use_the_unambiguous_alphabet()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => RecoveryCode.Generate()).ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
        foreach (string code in codes)
        {
            Assert.Matches("^[A-Z2-9]{5}-[A-Z2-9]{5}-[A-Z2-9]{5}-[A-Z2-9]{5}$", code);
            Assert.All(RecoveryCode.Normalize(code), c => Assert.Contains(c, RecoveryCode.Alphabet));
            Assert.DoesNotContain('O', code);
            Assert.DoesNotContain('I', code);
            Assert.DoesNotContain('L', code);
        }
    }

    [Fact]
    public void Recovery_code_input_ignores_dashes_spaces_and_case()
    {
        Assert.Equal("ABCDE23456", RecoveryCode.Normalize(" abcde-234 56 "));
        Assert.Equal("", RecoveryCode.Normalize(null));
    }
}
