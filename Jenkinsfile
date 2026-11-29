properties([
  disableConcurrentBuilds(),
  pipelineTriggers([githubPush()])
])

node {
  try{
    stage('CheckOut'){
      checkout([$class: 'GitSCM', branches: [[name: '*/master']], doGenerateSubmoduleConfigurations: false, extensions: [[$class: 'SubmoduleOption', disableSubmodules: false, parentCredentials: false, recursiveSubmodules: true, reference: '', trackingSubmodules: false]], submoduleCfg: [], userRemoteConfigs: [[url: 'https://github.com/xm-i/ElectricPowerMonitorService']]])
    }

    stage('Configuration'){
      configFileProvider([configFile(fileId: 'b202977b-aca6-4c36-9d5f-d4202e71311f', targetLocation: 'ElectricPowerMonitorService/appsettings.json')]) {}
    }

    stage('Build ElectricPowerMonitorService'){
      dotnetBuild configuration: 'Release', project: 'ElectricPowerMonitorService.sln', sdk: '.NET10', unstableIfWarnings: true
    }

    withCredentials( \
        bindings: [sshUserPrivateKey( \
          credentialsId: '02c7532f-3df9-4393-bddb-eca365b6fef9', \
          keyFileVariable: 'SSH_KEY')]) {
      stage('Deploy ElectricPowerMonitorService'){
        sh 'scp -pr -i ${SSH_KEY} ./ElectricPowerMonitorService/bin/Release/net10.0/* root@electric-power-monitor.internal:/opt/electric-power-monitor-service'
      }

      stage('Restart ElectricPowerMonitorService'){
        sh 'ssh -i ${SSH_KEY} root@electric-power-monitor.internal service electric_power_monitor restart'
      }
    }

    stage('Notify Slack'){
      slackSend(
        color: 'good',
        message: "電力消費量測定サービスのデプロイが完了しました。"
      )
    }
  }catch( Exception e ) {
      slackSend(
        color: 'danger',
        message: "電力消費量測定サービスのデプロイに失敗しました。"
      )
      throw e
  }
}