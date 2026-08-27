package main

import (
	"fmt"
	"os"

	"example.com/tgf/framework-server/internal/app"
	"github.com/thkhxm/tgf/v2/config"
)

func main() {
	if _, err := config.Load(); err != nil {
		fmt.Fprintln(os.Stderr, "加载配置失败：", err)
		os.Exit(1)
	}

	// TGF 统一处理 SIGINT/SIGTERM；业务入口只等待 Run 返回。
	<-app.NewServer().Run()
}
