// ネイティブのホストはプロセス内シングルトンなので、テストを並列実行しない
[assembly: CollectionBehavior(DisableTestParallelization = true)]
