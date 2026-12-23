using System;
using System.IO;
using System.Linq;
using Deepfall;
using Xunit;

public class RouterTests
{
    const string Sample = @"{
      ""object"": ""list"",
      ""data"": [
        { ""id"": ""tokenrouter/deepseek/deepseek-v4.1-flash-1214-free"", ""context_length"": 1000000, ""max_completion_tokens"": 128000,
          ""thinking_levels"": [""none"", ""low"", ""medium"", ""high"", ""xhigh"", ""max""],
          ""capabilities"": { ""vision"": true, ""tools"": true, ""reasoning"": true, ""contextWindow"": 1000000, ""maxOutput"": 128000 } },
        { ""id"": ""tokenharbor/deepseek-v4-flash"", ""capabilities"": { ""vision"": false, ""tools"": true, ""reasoning"": true } },
        { ""id"": ""tokenharbor/embed-only"", ""capabilities"": { ""vision"": true, ""tools"": false, ""reasoning"": false } },
        { ""id"": ""tokenharbor/no-levels"", ""capabilities"": { ""vision"": true, ""tools"": true, ""reasoning"": true } },
        { ""id"": ""tokenharbor/plain-vision"", ""capabilities"": { ""vision"": true, ""tools"": true, ""reasoning"": false } },
        { ""id"": ""tokenrouter/deepseek/deepseek-v4.1-flash-1214-free"", ""capabilities"": { ""vision"": true, ""tools"": true } }
      ]
    }";

    [Fact]
    public void ModelListKeepsOnlyVisionAndToolModelsWithTheirCapacities()
    {
        var models = RouterCatalog.ParseModels(Sample, out var total);
        Assert.Equal(6, total);
        Assert.Equal(new[] { "tokenrouter/deepseek/deepseek-v4.1-flash-1214-free", "tokenharbor/no-levels", "tokenharbor/plain-vision" }, models.Select(m => m.Id));
        var flash = models[0];
        Assert.Equal(1000000, flash.ContextWindow);
        Assert.Equal(128000, flash.MaxTokens);
        Assert.True(flash.Reasoning);
        Assert.Equal(new[] { "off", "low", "medium", "high", "xhigh", "max" }, flash.ThinkingLevels.OrderBy(LevelOrder));
        var plain = models[2];
        Assert.False(plain.Reasoning);
        Assert.Equal(1000000, plain.ContextWindow);
        Assert.Equal(128000, plain.MaxTokens);
        Assert.Empty(plain.ThinkingLevels);
        Assert.Throws<FormatException>(() => RouterCatalog.ParseModels("{}", out _));
        Assert.Throws<FormatException>(() => RouterCatalog.ParseModels("not json", out _));
    }

    static int LevelOrder(string level) => Array.IndexOf(new[] { "off", "low", "medium", "high", "xhigh", "max" }, level);

    [Fact]
    public void ProfileMirrorsTheSelectedModelsVisionAndThinkingLevels()
    {
        var models = RouterCatalog.ParseModels(Sample, out _);
        var profile = RouterCatalog.Profile(models[0]);
        Assert.Equal(models[0].Id, (string?)profile["id"]);
        Assert.Equal(1000000, (int)profile["contextWindow"]!);
        Assert.Equal(128000, (int)profile["maxTokens"]!);
        Assert.Equal(new[] { "text", "image" }, profile["input"]!.Values<string>());
        var efforts = (Newtonsoft.Json.Linq.JObject)profile["reasoningEfforts"]!;
        Assert.Equal(Newtonsoft.Json.Linq.JTokenType.Null, efforts["off"]!.Type);
        Assert.Equal("high", (string?)efforts["high"]);
        Assert.Equal("max", (string?)efforts["max"]);
        Assert.Null(efforts["minimal"]);
        // A reasoning model without declared levels gets no invented effort map; a non-reasoning one says so.
        Assert.Null(RouterCatalog.Profile(models[1])["reasoningEfforts"]);
        Assert.Equal(false, (bool?)RouterCatalog.Profile(models[2])["reasoningEfforts"]);
        Assert.Equal(new[] { "text", "image" }, RouterCatalog.Profile(models[2])["input"]!.Values<string>());
    }

    [Fact]
    public void PickPrefersTheSavedModelThenTheDeepSeekFlashDefaultThenAnyFlashThenTheFirst()
    {
        var models = RouterCatalog.ParseModels(Sample, out _).Select(m => new RouterModel { Id = m.Id }).ToList();
        Assert.Equal(models[1].Id, RouterCatalog.Pick(models, models[1].Id).Id);
        Assert.Equal("tokenrouter/deepseek/deepseek-v4.1-flash-1214-free", RouterCatalog.Pick(models, "gone").Id);
        var other = models.Where(m => m.Id != RouterCatalog.PreferredModel).ToList();
        Assert.StartsWith("tokenharbor/", RouterCatalog.Pick(other, null).Id);
        var noFlash = other.Where(m => !m.Id.Contains("flash")).ToList();
        Assert.Same(noFlash[0], RouterCatalog.Pick(noFlash, null));
    }

    [Fact]
    public void GatewayUrlsAndPrefsRoundTripWithoutStoringAKey()
    {
        Assert.Equal("http://127.0.0.1:20128/v1", RouterCatalog.NormalizeUrl(" http://127.0.0.1:20128/v1/ "));
        Assert.Equal("https://gateway.example/openai/v1", RouterCatalog.NormalizeUrl("https://gateway.example/openai/v1"));
        Assert.Null(RouterCatalog.NormalizeUrl("ftp://127.0.0.1/v1"));
        Assert.Null(RouterCatalog.NormalizeUrl("localhost:20128/v1"));
        Assert.Null(RouterCatalog.NormalizeUrl("http://user:secret@localhost:20128/v1"));
        Assert.Null(RouterCatalog.NormalizeUrl("http://localhost:20128/v1?key=secret"));
        Assert.Equal("http://127.0.0.1:20128/v1/models", RouterCatalog.Endpoint("http://127.0.0.1:20128/v1/", "/models"));

        var folder = Path.Combine(Path.GetTempPath(), "df-router-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "panel.json");
        try
        {
            var defaults = new Prefs();
            Assert.Equal("deepseek", defaults.Provider);
            Assert.Equal("http://127.0.0.1:20128/v1", defaults.RouterUrl);
            Assert.Empty(defaults.RouterModels);
            Assert.Null(defaults.RouterProfile);
            var models = RouterCatalog.ParseModels(Sample, out _);
            var selected = models[0];
            defaults.Provider = "ninerouter";
            defaults.RouterModelId = selected.Id;
            defaults.RouterProfile = RouterCatalog.Profile(selected);
            defaults.RouterModels = models;
            defaults.Save(path);
            var json = File.ReadAllText(path);
            Assert.DoesNotContain("sk-", json);
            var loaded = Prefs.Load(path);
            Assert.Equal("ninerouter", loaded.Provider);
            Assert.Equal(selected.Id, loaded.RouterModelId);
            Assert.Equal(models.Count, loaded.RouterModels.Count);
            Assert.Equal((string?)loaded.RouterProfile!["id"], selected.Id);
            // A prefs file from the previous release keeps the official DeepSeek default.
            File.WriteAllText(path, "{\"Hotkey\":\"Alt+Space\"}");
            Assert.Equal("deepseek", Prefs.Load(path).Provider);
        }
        finally { Directory.Delete(folder, true); }
    }
}
