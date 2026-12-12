// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiApiKeyStoreTests
	{
		private const string Resource = "Files:AiApiKey";
		private const string User = "ApiKey";

		[TestMethod]
		public void GetApiKey_VaultHasValue_ReturnsVaultValue()
		{
			var vault = new FakeVault();
			vault.Secrets[(Resource, User)] = "vault-key";
			var store = new AiApiKeyStore(vault);

			Assert.AreEqual("vault-key", store.GetApiKey());
		}

		[TestMethod]
		public void SetApiKey_VaultUnavailable_KeepsKeyInMemoryOnly()
		{
			var vault = new FakeVault { CanSave = false };
			var store = new AiApiKeyStore(vault);

			store.SetApiKey("memory-key");

			Assert.IsFalse(store.IsPersisted);
			Assert.AreEqual("memory-key", store.GetApiKey());
		}

		[TestMethod]
		public void GetApiKey_VaultThrows_FallsBackToMemory()
		{
			var store = new AiApiKeyStore(new ThrowingVault());

			store.SetApiKey("memory-key");

			Assert.IsFalse(store.IsPersisted);
			Assert.AreEqual("memory-key", store.GetApiKey());
		}

		[TestMethod]
		public void SetApiKey_Empty_ClearsVaultAndMemory()
		{
			var vault = new FakeVault();
			var store = new AiApiKeyStore(vault);
			store.SetApiKey("saved-key");
			Assert.IsTrue(store.IsPersisted);

			store.SetApiKey(string.Empty);

			Assert.IsFalse(store.IsPersisted);
			Assert.AreEqual(string.Empty, store.GetApiKey());
			Assert.AreEqual(1, vault.DeleteCount);
			Assert.IsFalse(vault.Secrets.ContainsKey((Resource, User)));
		}

		private sealed class FakeVault : IAiCredentialVault
		{
			public Dictionary<(string Resource, string User), string> Secrets { get; } = new();

			public bool CanSave { get; set; } = true;

			public int DeleteCount { get; private set; }

			public bool TrySave(string resource, string user, string secret)
			{
				if (!CanSave)
					return false;

				Secrets[(resource, user)] = secret;
				return true;
			}

			public bool TryDelete(string resource, string user)
			{
				DeleteCount++;
				return Secrets.Remove((resource, user));
			}

			public string? TryGet(string resource, string user)
				=> Secrets.TryGetValue((resource, user), out var secret) ? secret : null;
		}

		private sealed class ThrowingVault : IAiCredentialVault
		{
			public bool TrySave(string resource, string user, string secret)
				=> throw new InvalidOperationException("The credential vault is unavailable.");

			public bool TryDelete(string resource, string user)
				=> throw new InvalidOperationException("The credential vault is unavailable.");

			public string? TryGet(string resource, string user)
				=> throw new InvalidOperationException("The credential vault is unavailable.");
		}
	}
}
