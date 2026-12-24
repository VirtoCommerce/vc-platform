angular.module('platformWebApp').controller('platformWebApp.newAccountWizardController',
    ['$scope', 'platformWebApp.bladeNavigationService', 'platformWebApp.accounts', 'platformWebApp.roles', 'platformWebApp.passwordValidationService', 'platformWebApp.accountOptions', 'platformWebApp.userManagementOptions', 'platformWebApp.authService',
        function ($scope, bladeNavigationService, accounts, roles, passwordValidationService, accountOptions, userManagementOptions, authService) {
            var blade = $scope.blade;
            blade.headIcon = 'fas fa-key';

            // A new account gets a password only from a user who may set passwords (update:credentials); without one, an employee or
            // integration account signs in with SSO or an API key and its Password method is disabled
            blade.canSetPassword = authService.checkPermission('platform:security:update:credentials');
            blade.setPassword = false;

            $scope.isCustomerAccountType = function () {
                return !blade.currentEntity.userType || blade.currentEntity.userType === 'Customer';
            };

            var promise = roles.search({ takeCount: 10000 }).$promise;

            function initializeBlade(data) {
                promise.then(function (promiseData) {
                    blade.isLoading = false;
                    blade.allRoles = promiseData.results;
                });

                // Only the account types the signed-in user may create users of; the default one first
                accountOptions.load().then(function (options) {
                    if (!options) {
                        return;
                    }

                    blade.accountTypeItems = _.filter(options.accountTypes, function (x) { return _.contains(options.creatableAccountTypes, x.key); });
                    blade.accountStatusItems = options.accountStatuses;
                    blade.currentEntity.status = options.defaultAccountStatus;
                    blade.currentEntity.userType = _.contains(options.creatableAccountTypes, options.defaultAccountType)
                        ? options.defaultAccountType
                        : _.first(options.creatableAccountTypes);
                });
            }

            // The roles the signed-in user may assign to a user of the selected account type; only the answer to the latest
            // request counts, so a quick change of the type does not show the roles of the previous one
            var rolesRequest = 0;
            $scope.$watchGroup(['blade.allRoles', 'blade.currentEntity.userType'], function () {
                if (!blade.allRoles) {
                    return;
                }

                var allRoles = blade.allRoles;
                var request = ++rolesRequest;
                userManagementOptions.load(null, blade.currentEntity.userType).then(function (options) {
                    if (request === rolesRequest && allRoles === blade.allRoles) {
                        blade.currentEntities = _.filter(allRoles, function (x) { return userManagementOptions.isAssignable(options, x.name); });
                    }
                });
            });

            blade.selectNode = function (node) {
                $scope.selectedNodeId = node.id;

                var newBlade = {
                    id: 'roleDetails',
                    data: node,
                    title: node.name,
                    subtitle: 'platform.blades.role-detail.subtitle',
                    controller: 'platformWebApp.roleDetailController',
                    template: '$(Platform)/Scripts/app/security/blades/role-detail.tpl.html'
                };

                bladeNavigationService.showBlade(newBlade, blade);
            };

            $scope.validatePasswordAsync = function (value) {
                return passwordValidationService.validateUserPasswordAsync(blade.currentEntity.userName, value);
            }

            $scope.saveChanges = function () {
                if (blade.setPassword && blade.currentEntity.password !== blade.currentEntity.newPassword2) {
                    blade.error = 'Error: passwords don\'t match!';
                    return;
                }

                blade.isLoading = true;
                blade.error = undefined;
                var postData = angular.copy(blade.currentEntity);
                postData.newPassword2 = undefined;
                if (!blade.setPassword) {
                    postData.password = undefined;
                }
                postData.roles = _.where(blade.currentEntities, { $selected: true });

                accounts.save(postData, function (result) {
                    if (result.succeeded) {
                        blade.parentBlade.refresh();
                        blade.parentBlade.selectNode(postData);
                    }
                    else {
                        bladeNavigationService.setError(result.errors.join(' '), blade);
                    }
                }, function (error) {
                    bladeNavigationService.setError(error, blade);
                });
            };

            // actions on load
            initializeBlade(blade.currentEntity);
        }]);
