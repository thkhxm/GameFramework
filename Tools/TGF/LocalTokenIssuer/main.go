// LocalTokenIssuer 仅为 Unity 本地联调签发短期登录令牌，并直接写入已忽略临时文件。
package main

import (
	"errors"
	"os"
	"time"

	"github.com/thkhxm/tgf/v2/config"
	"github.com/thkhxm/tgf/v2/rpc"
)

const tokenLifetime = 5 * time.Minute

func main() {
	if _, err := config.Load(); err != nil {
		panic("本地开发配置加载失败")
	}
	userID := os.Getenv("TGF_STAGE6_USER_ID")
	outputFile := os.Getenv("TGF_STAGE6_TOKEN_OUTPUT_FILE")
	if userID == "" || outputFile == "" {
		panic(errors.New("缺少本地联调用户或令牌输出路径"))
	}
	token, err := rpc.GenerateLoginToken(userID, tokenLifetime)
	if err != nil {
		panic("本地短期登录令牌签发失败")
	}
	if err := os.WriteFile(outputFile, []byte(token), 0o600); err != nil {
		panic("本地短期登录令牌写入失败")
	}
}
