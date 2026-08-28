'use strict';

const fs = require('fs');
const path = require('path');

function readArguments(argv) {
  const result = {};
  for (let index = 0; index < argv.length; index += 2) {
    const key = argv[index];
    const value = argv[index + 1];
    if (!key || !key.startsWith('--') || value === undefined) {
      throw new Error('浏览器冒烟参数必须使用 --名称 值 成对传入。');
    }

    result[key.slice(2)] = value;
  }

  return result;
}

function loadPlaywright(modulePath) {
  const candidates = modulePath
    ? [path.resolve(modulePath)]
    : ['playwright', '@playwright/test'];

  const failures = [];
  for (const candidate of candidates) {
    try {
      const playwright = require(candidate);
      let packagePath;
      if (path.isAbsolute(candidate)) {
        packagePath = path.join(candidate, 'package.json');
      } else {
        packagePath = require.resolve(`${candidate}/package.json`);
      }

      const packageDocument = JSON.parse(fs.readFileSync(packagePath, 'utf8'));
      if (!playwright.chromium) {
        throw new Error('模块未导出 chromium 浏览器类型。');
      }

      return {
        playwright,
        packageName: packageDocument.name,
        packageVersion: packageDocument.version,
      };
    } catch (error) {
      failures.push(`${candidate}: ${error.message}`);
    }
  }

  const failure = new Error(
    `未找到可用的 Playwright 模块。必须先在受锁文件约束的工具环境中安装 playwright 或 @playwright/test。${failures.join(' | ')}`,
  );
  failure.blocked = true;
  throw failure;
}

function isEnvironmentBlock(error) {
  const message = String(error && error.message ? error.message : error);
  return /Executable doesn't exist|Please run the following command to download new browsers|Host system is missing dependencies|browserType\.launch:.*executable/i.test(
    message,
  );
}

function isStructuredTgfFailure(text) {
  return /^[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)/m.test(
    text,
  );
}

function assertSmokeIdentitySequence(consoleLines, args) {
  const identityTokens = [
    `profileId="${args['profile-id']}"`,
    `target="${args.target}"`,
    `buildNumber="${args['build-number']}"`,
    `sourceRevision="${args['source-revision']}"`,
    `manifestSha256="${args['manifest-sha256']}"`,
  ];
  const identityIndex = consoleLines.findIndex(
    (line) => line.includes('[TGF]') && identityTokens.every((token) => line.includes(token)),
  );
  const messagePackAotIndex = consoleLines.findIndex((line) =>
    line.includes('[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]'),
  );
  const fullReadyIndex = consoleLines.findIndex((line) =>
    line.includes('[FRAMEWORK_SMOKE_FULL_READY]'),
  );
  const shutdownReadyIndex = consoleLines.findIndex((line) =>
    line.includes('[FRAMEWORK_SMOKE_SHUTDOWN_READY]'),
  );

  if (
    consoleLines.some((line) =>
      line.includes('[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]') ||
      line.includes('[FRAMEWORK_SMOKE_FAILED]'),
    )
  ) {
    throw new Error('WebGL Player 控制台包含启动或冒烟失败标记。');
  }
  if (consoleLines.some(isStructuredTgfFailure)) {
    throw new Error('WebGL Player 控制台包含 TGF 结构化 Error/Fatal/Critical 事件。');
  }
  for (const marker of [
    '[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]',
    '[FRAMEWORK_SMOKE_FULL_READY]',
    '[FRAMEWORK_SMOKE_SHUTDOWN_READY]',
  ]) {
    const count = consoleLines.reduce(
      (total, line) => total + (line.split(marker).length - 1),
      0,
    );
    if (count !== 1) {
      throw new Error(`WebGL Player 控制台中的 ${marker} 必须恰好出现一次，实际为 ${count} 次。`);
    }
  }
  if (identityIndex < 0) {
    throw new Error('WebGL Player 控制台缺少与本轮 BuildManifest 完全一致的身份日志。');
  }
  if (messagePackAotIndex <= identityIndex) {
    throw new Error('WebGL MessagePack IL2CPP AOT 就绪标记未出现在 BuildManifest 身份之后。');
  }
  if (fullReadyIndex <= messagePackAotIndex) {
    throw new Error('WebGL 完整就绪标记未出现在 MessagePack IL2CPP AOT 就绪之后。');
  }
  if (shutdownReadyIndex <= fullReadyIndex) {
    throw new Error('WebGL 安全关闭标记未出现在完整就绪之后。');
  }
}

function assertTerminalBrowserState(
  consoleLines,
  args,
  terminalFailures,
  browserConnected = true,
) {
  assertSmokeIdentitySequence(consoleLines, args);
  if (terminalFailures.length > 0) {
    throw terminalFailures[0];
  }
  if (!browserConnected) {
    throw new Error('WebGL Chromium 在终态稳定窗口内断连或崩溃。');
  }
}

async function assertStableTerminalBrowserState(
  consoleLines,
  args,
  terminalFailures,
  browser,
  delayMilliseconds = 1000,
) {
  await new Promise((resolve) => setTimeout(resolve, delayMilliseconds));
  assertTerminalBrowserState(
    consoleLines,
    args,
    terminalFailures,
    browser.isConnected(),
  );
  return true;
}

async function run(options = {}) {
  const rawArguments = options.arguments || process.argv.slice(2);
  const playwrightLoader = options.playwrightLoader || loadPlaywright;
  const writeLog = options.writeLog || console.log;
  const writeError = options.writeError || console.error;
  if (
    rawArguments.length === 1 &&
    rawArguments[0] === '--contract-main-dispatch'
  ) {
    const contractArgs = {
      'profile-id': 'contract-profile',
      target: 'ContractTarget',
      'build-number': 'contract-build',
      'source-revision': '0123456789abcdef0123456789abcdef01234567',
      'manifest-sha256': 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa',
    };
    const contractLines = [
      '[TGF] severity=Information profileId="contract-profile" target="ContractTarget" buildNumber="contract-build" sourceRevision="0123456789abcdef0123456789abcdef01234567" manifestSha256="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"',
      '[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]',
      '[FRAMEWORK_SMOKE_FULL_READY]',
      '[FRAMEWORK_SMOKE_SHUTDOWN_READY]',
    ];
    await assertStableTerminalBrowserState(
      contractLines,
      contractArgs,
      [],
      { isConnected: () => true },
      0,
    );
    writeLog('[FRAMEWORK_WEBGL_MAIN_DISPATCH_READY]');
    return;
  }

  const args = readArguments(rawArguments);
  const url = args.url;
  const timeoutMilliseconds = Number(args['timeout-ms']);
  const requiredIdentityArguments = [
    'profile-id',
    'target',
    'build-number',
    'source-revision',
    'manifest-sha256',
  ];
  if (
    !url ||
    !Number.isInteger(timeoutMilliseconds) ||
    timeoutMilliseconds < 10000 ||
    requiredIdentityArguments.some((name) => !args[name])
  ) {
    throw new Error('必须提供有效的 URL、超时与本轮 BuildManifest 完整身份参数。');
  }

  const loaded = playwrightLoader(args['module-path'] || '');
  writeLog(
    `[FRAMEWORK_PLAYWRIGHT_VERSION] package=${loaded.packageName} version=${loaded.packageVersion}`,
  );

  let browser;
  try {
    browser = await loaded.playwright.chromium.launch({ headless: true });
  } catch (error) {
    if (isEnvironmentBlock(error)) {
      error.blocked = true;
    }

    throw error;
  }

  const consoleLines = [];
  const terminalFailures = [];
  let rejectMarker = () => {};
  let browserCloseRequested = false;
  let smokeValidated = false;
  browser.on('disconnected', () => {
    if (browserCloseRequested) {
      return;
    }

    const failure = new Error('WebGL Chromium 在冒烟完成前断连或崩溃。');
    terminalFailures.push(failure);
    rejectMarker(failure);
  });

  try {
    const page = await browser.newPage({ viewport: { width: 1280, height: 720 } });
    let resolveMarker;
    const markerPromise = new Promise((resolve, reject) => {
      resolveMarker = resolve;
      rejectMarker = reject;
    });

    const timer = setTimeout(() => {
      rejectMarker(
        new Error(`WebGL Player 在 ${timeoutMilliseconds} 毫秒内未输出安全关闭标记。`),
      );
    }, timeoutMilliseconds);

    page.on('console', (message) => {
      const text = message.text();
      consoleLines.push(text);
      writeLog(`[浏览器控制台:${message.type()}] ${text}`);
      if (
        text.includes('[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]') ||
        text.includes('[FRAMEWORK_SMOKE_FAILED]') ||
        isStructuredTgfFailure(text)
      ) {
        const failure = new Error(
          `WebGL Player 记录了明确失败标记或结构化错误事件：${text}`,
        );
        terminalFailures.push(failure);
        rejectMarker(failure);
        return;
      }

      if (text.includes('[FRAMEWORK_SMOKE_SHUTDOWN_READY]')) {
        try {
          assertSmokeIdentitySequence(consoleLines, args);
          resolveMarker();
        } catch (error) {
          rejectMarker(error);
        }
      }
    });
    page.on('pageerror', (error) => {
      writeError(`[浏览器页面异常] ${error.stack || error.message}`);
      const failure = new Error(`WebGL 页面发生未处理异常：${error.message}`);
      terminalFailures.push(failure);
      rejectMarker(failure);
    });
    page.on('crash', () => {
      const failure = new Error('WebGL 浏览器页面发生崩溃。');
      terminalFailures.push(failure);
      rejectMarker(failure);
    });
    page.on('requestfailed', (request) => {
      writeError(
        `[浏览器请求失败] ${request.method()} ${request.url()} ${request.failure()?.errorText || ''}`,
      );
    });

    try {
      const response = await page.goto(url, {
        waitUntil: 'load',
        timeout: timeoutMilliseconds,
      });
      if (!response || !response.ok()) {
        throw new Error(
          `WebGL 首页 HTTP 状态无效：${response ? response.status() : '无响应'}。`,
        );
      }

      await page.waitForSelector('canvas', {
        state: 'attached',
        timeout: timeoutMilliseconds,
      });
      await markerPromise;
      smokeValidated = await assertStableTerminalBrowserState(
        consoleLines,
        args,
        terminalFailures,
        browser,
        options.stableDelayMilliseconds,
      );
    } finally {
      clearTimeout(timer);
    }
  } finally {
    try {
      if (smokeValidated) {
        assertTerminalBrowserState(
          consoleLines,
          args,
          terminalFailures,
          browser.isConnected(),
        );
      }
    } finally {
      browserCloseRequested = true;
      if (browser.isConnected()) {
        await browser.close();
      }
    }
  }

  writeLog('[FRAMEWORK_WEBGL_PLAYER_SMOKE_READY]');
}

module.exports = {
  assertSmokeIdentitySequence,
  assertStableTerminalBrowserState,
  assertTerminalBrowserState,
  isStructuredTgfFailure,
  run,
};

if (require.main === module) {
  run().catch((error) => {
    const prefix = error && error.blocked
      ? '[FRAMEWORK_WEBGL_SMOKE_BLOCKED]'
      : '[FRAMEWORK_WEBGL_SMOKE_FAILED]';
    console.error(`${prefix} ${error && error.stack ? error.stack : error}`);
    process.exitCode = error && error.blocked ? 3 : 1;
  });
}
