namespace Peerfluence.Tests;

// Tests that change the application's resource culture must have exclusive access to it.
[CollectionDefinition("Localization", DisableParallelization = true)]
public sealed class LocalizationCollectionDefinition;
