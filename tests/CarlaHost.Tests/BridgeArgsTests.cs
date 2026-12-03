using System.Text.Json;
using CarlaHost.Core;

namespace CarlaHost.Tests;

public class BridgeArgsTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Prop_MissingOrNotObject_Throws()
    {
        Assert.Equal("引数がありません: x", Assert.Throws<ArgumentException>(() => BridgeArgs.Prop(J("{}"), "x")).Message);
        Assert.Throws<ArgumentException>(() => BridgeArgs.Prop(default, "x"));
        Assert.Throws<ArgumentException>(() => BridgeArgs.Prop(J("[1]"), "x"));
    }

    [Theory]
    [InlineData("{\"x\":3}", 3)]
    [InlineData("{\"x\":2.6}", 3)]
    [InlineData("{\"x\":-5}", -5)]
    public void Int_Valid(string json, int expected) => Assert.Equal(expected, BridgeArgs.Int(J(json), "x"));

    [Theory]
    [InlineData("{\"x\":\"1\"}")]
    [InlineData("{\"x\":true}")]
    [InlineData("{\"x\":null}")]
    [InlineData("{\"x\":[1]}")]
    [InlineData("{\"x\":{}}")]
    [InlineData("{\"x\":1e12}")]
    [InlineData("{\"x\":-1e12}")]
    public void Int_Invalid_Throws(string json)
        => Assert.Equal("整数で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.Int(J(json), "x")).Message);

    [Fact]
    public void NonNegInt_Negative_Throws()
    {
        Assert.Equal(0, BridgeArgs.NonNegInt(J("{\"x\":0}"), "x"));
        Assert.Equal("0 以上を指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.NonNegInt(J("{\"x\":-1}"), "x")).Message);
    }

    [Fact]
    public void Float_Valid() => Assert.Equal(0.5f, BridgeArgs.Float(J("{\"x\":0.5}"), "x"));

    [Theory]
    [InlineData("{\"x\":\"1\"}")]
    [InlineData("{\"x\":false}")]
    [InlineData("{\"x\":null}")]
    [InlineData("{\"x\":[]}")]
    [InlineData("{\"x\":{}}")]
    public void Float_WrongType_Throws(string json)
        => Assert.Equal("数で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.Float(J(json), "x")).Message);

    [Fact]
    public void Float_OutOfRange_Throws()
        => Assert.Equal("値が大きすぎます: x", Assert.Throws<ArgumentException>(() => BridgeArgs.Float(J("{\"x\":1e40}"), "x")).Message);

    [Fact]
    public void Port_Range()
    {
        Assert.Equal(0, BridgeArgs.Port(J("{\"x\":0}"), "x"));
        Assert.Equal(65535, BridgeArgs.Port(J("{\"x\":65535}"), "x"));
        Assert.Throws<ArgumentException>(() => BridgeArgs.Port(J("{\"x\":65536}"), "x"));
        Assert.Throws<ArgumentException>(() => BridgeArgs.Port(J("{\"x\":-1}"), "x"));
        Assert.Throws<ArgumentException>(() => BridgeArgs.Port(J("{\"x\":1e12}"), "x"));
        Assert.Throws<ArgumentException>(() => BridgeArgs.Port(J("{\"x\":\"80\"}"), "x"));
    }

    [Fact]
    public void InRange_Works()
    {
        Assert.Null(BridgeArgs.InRange(null, 1, 10, "値"));
        Assert.Equal(5, BridgeArgs.InRange(5, 1, 10, "値"));
        Assert.Equal("値は 1〜10 で指定してください", Assert.Throws<ArgumentException>(() => BridgeArgs.InRange(11, 1, 10, "値")).Message);
        Assert.Throws<ArgumentException>(() => BridgeArgs.InRange(0, 1, 10, "値"));
    }

    [Fact]
    public void ClientName_TrimsAndValidates()
    {
        Assert.Equal("Chainlet", BridgeArgs.ClientName("  Chainlet "));
        Assert.Equal("", BridgeArgs.ClientName("   "));
        Assert.Throws<ArgumentException>(() => BridgeArgs.ClientName("a/b"));
        Assert.Throws<ArgumentException>(() => BridgeArgs.ClientName(new string('a', 65)));
    }

    [Fact]
    public void Bool_ValidAndInvalid()
    {
        Assert.True(BridgeArgs.Bool(J("{\"x\":true}"), "x"));
        Assert.False(BridgeArgs.Bool(J("{\"x\":false}"), "x"));
        foreach (var json in new[] { "{\"x\":1}", "{\"x\":\"true\"}", "{\"x\":null}", "{\"x\":[]}", "{\"x\":{}}" })
            Assert.Equal("true か false で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.Bool(J(json), "x")).Message);
    }

    [Fact]
    public void Str_ValidAndInvalid()
    {
        Assert.Equal("abc", BridgeArgs.Str(J("{\"x\":\"abc\"}"), "x"));
        Assert.Equal("", BridgeArgs.Str(J("{\"x\":null}"), "x"));
        foreach (var json in new[] { "{\"x\":1}", "{\"x\":true}", "{\"x\":[]}", "{\"x\":{}}" })
            Assert.Equal("文字列で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.Str(J(json), "x")).Message);
    }

    [Theory]
    [InlineData("{\"x\":\"abc\"}", "abc")]
    [InlineData("{\"x\":\"\"}", null)]
    [InlineData("{\"x\":null}", null)]
    [InlineData("{\"x\":1}", null)]
    [InlineData("{}", null)]
    public void OptStr_Works(string json, string? expected) => Assert.Equal(expected, BridgeArgs.OptStr(J(json), "x"));

    [Fact]
    public void OptStr_NotObject_Null() => Assert.Null(BridgeArgs.OptStr(default, "x"));

    [Theory]
    [InlineData("{\"x\":44100}", 44100)]
    [InlineData("{\"x\":null}", null)]
    [InlineData("{}", null)]
    public void NullableInt_Valid(string json, int? expected) => Assert.Equal(expected, BridgeArgs.NullableInt(J(json), "x"));

    [Fact]
    public void NullableInt_NotObject_Null() => Assert.Null(BridgeArgs.NullableInt(default, "x"));

    [Theory]
    [InlineData("{\"x\":\"1\"}")]
    [InlineData("{\"x\":true}")]
    [InlineData("{\"x\":[1]}")]
    [InlineData("{\"x\":{}}")]
    [InlineData("{\"x\":1e12}")]
    public void NullableInt_Invalid_Throws(string json)
        => Assert.Equal("整数で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.NullableInt(J(json), "x")).Message);

    [Fact]
    public void StrArray_Valid()
    {
        Assert.Equal(new[] { "a", "b" }, BridgeArgs.StrArray(J("{\"x\":[\"a\",\"b\"]}"), "x"));
        Assert.Empty(BridgeArgs.StrArray(J("{\"x\":[]}"), "x"));
    }

    [Theory]
    [InlineData("{\"x\":\"a\"}")]
    [InlineData("{\"x\":null}")]
    [InlineData("{\"x\":{}}")]
    [InlineData("{\"x\":1}")]
    public void StrArray_NotArray_Throws(string json)
        => Assert.Equal("配列で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.StrArray(J(json), "x")).Message);

    [Theory]
    [InlineData("{\"x\":[\"a\",1]}")]
    [InlineData("{\"x\":[null]}")]
    [InlineData("{\"x\":[[]]}")]
    public void StrArray_BadElement_Throws(string json)
        => Assert.Equal("文字列の配列で指定してください: x", Assert.Throws<ArgumentException>(() => BridgeArgs.StrArray(J(json), "x")).Message);

    [Fact]
    public void ErrorText_ExpectedExceptionsKeepMessage()
    {
        Assert.Equal("m", BridgeArgs.ErrorText(new ArgumentException("m")));
        Assert.Equal("m", BridgeArgs.ErrorText(new ArgumentOutOfRangeException(null, "m")).Split(" (Parameter")[0]);
        Assert.Equal("m", BridgeArgs.ErrorText(new InvalidOperationException("m")));
        Assert.Equal("m", BridgeArgs.ErrorText(new IOException("m")));
        Assert.Equal("m", BridgeArgs.ErrorText(new FileNotFoundException("m")));
        Assert.Equal("m", BridgeArgs.ErrorText(new UnauthorizedAccessException("m")));
    }

    [Fact]
    public void ErrorText_UnexpectedExceptionsHideDetail()
    {
        const string generic = "予期しないエラーが起きました（詳しくはログを見てください）";
        Assert.Equal(generic, BridgeArgs.ErrorText(new NullReferenceException("secret")));
        Assert.Equal(generic, BridgeArgs.ErrorText(new FormatException("secret")));
        Assert.False(BridgeArgs.IsExpected(new NullReferenceException()));
        Assert.True(BridgeArgs.IsExpected(new IOException()));
    }
}
