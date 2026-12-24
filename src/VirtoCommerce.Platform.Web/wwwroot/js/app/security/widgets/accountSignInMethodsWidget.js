angular.module('platformWebApp')
    .controller('platformWebApp.accountSignInMethodsWidgetController',
        ['$scope', '$timeout', 'platformWebApp.bladeNavigationService', 'platformWebApp.accounts', function ($scope, $timeout, bladeNavigationService, accounts) {
            var blade = $scope.widget.blade;

            var userId = null;

            if (blade.data) {
                userId = blade.data.id;
            }
            else if (blade.currentEntity) {
                var account = _.first(blade.currentEntity.securityAccounts);
                if (account) {
                    userId = account.id;
                }
            }

            $scope.activeCount = 0;
            $scope.totalCount = 0;

            function refresh() {
                if (!userId) {
                    return;
                }

                accounts.getSignInMethods({ id: userId }, function (data) {
                    $scope.totalCount = data.methods.length;
                    $scope.activeCount = _.filter(data.methods, function (x) { return x.isActive; }).length;
                });
            }

            $scope.openBlade = function () {
                if (!userId) {
                    return;
                }

                var newBlade = {
                    id: 'accountSignInMethods',
                    userId: userId,
                    onChanged: function () {
                        refresh();
                        $scope.$emit('accountSignInMethodsChanged');
                        if (angular.isFunction(blade.refresh)) {
                            blade.refresh(false);
                        }
                    },
                    controller: 'platformWebApp.accountSignInMethodsController',
                    template: '$(Platform)/Scripts/app/security/blades/account-sign-in-methods.tpl.html'
                };
                bladeNavigationService.showBlade(newBlade, blade);
            };

            $scope.$on('accountPasswordChanged', function () {
                $timeout(refresh);
            });

            refresh();
        }]);
